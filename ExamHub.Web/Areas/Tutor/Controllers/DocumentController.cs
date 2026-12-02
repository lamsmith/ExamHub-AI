using System.Text.Json;
using ExamHub.Domain.Entities;
using ExamHub.Domain.Enums;
using ExamHub.Infrastructure.Persistence;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamHub.Web.Areas.Tutor.Controllers;

[Area("Tutor")]
[Authorize(Roles = "Tutor,Admin")]
public class DocumentController : Controller
{
    private const long MaxPdfBytes = 50 * 1024 * 1024; // 50 MB
    private const long MaxAudioBytes = 25 * 1024 * 1024; // 25 MB
    private static readonly HashSet<string> AllowedAudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".ogg", ".m4a", ".webm"
    };

    private readonly ApplicationDbContext _context;
    private readonly IPdfExtractorService _pdfExtractorService;
    private readonly IAiQuestionGeneratorService _aiQuestionGeneratorService;
    private readonly ILogger<DocumentController> _logger;

    public DocumentController(
        ApplicationDbContext context,
        IPdfExtractorService pdfExtractorService,
        IAiQuestionGeneratorService aiQuestionGeneratorService,
        ILogger<DocumentController> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _pdfExtractorService = pdfExtractorService ?? throw new ArgumentNullException(nameof(pdfExtractorService));
        _aiQuestionGeneratorService = aiQuestionGeneratorService ?? throw new ArgumentNullException(nameof(aiQuestionGeneratorService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var exams = await _context.Exams
            .Include(e => e.Questions)
            .Include(e => e.ExamResults)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);

        return View(exams);
    }

    [HttpGet]
    public IActionResult Upload()
    {
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxPdfBytes + MaxAudioBytes)]
    public async Task<IActionResult> Upload(
        IFormFile pdfFile,
        IFormFile? audioFile,
        string title,
        string description,
        ExamModuleType moduleType,
        int durationMinutes,
        double passPercentage,
        CancellationToken ct)
    {
        if (pdfFile == null || pdfFile.Length == 0)
        {
            ModelState.AddModelError("PdfFile", "Please upload a valid PDF file.");
            return View();
        }

        if (pdfFile.Length > MaxPdfBytes)
        {
            ModelState.AddModelError("PdfFile", "PDF file exceeds the 50 MB maximum size limit.");
            return View();
        }

        if (!pdfFile.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError("PdfFile", "Only PDF files are accepted.");
            return View();
        }

        string? audioFilePath = null;
        if (audioFile != null && audioFile.Length > 0)
        {
            var (savedPath, audioError) = await SaveExamAudioAsync(audioFile, ct);
            if (audioError != null)
            {
                ModelState.AddModelError("AudioFile", audioError);
                return View();
            }
            audioFilePath = savedPath;
        }

        var exam = new Exam(title, description, moduleType, durationMinutes, passPercentage, audioFilePath);

        try
        {
            using var stream = new MemoryStream();
            await pdfFile.CopyToAsync(stream, ct);
            stream.Position = 0;

            // Validate PDF magic header (%PDF-)
            var headerBytes = new byte[5];
            var read = await stream.ReadAsync(headerBytes, 0, 5, ct);
            if (read < 5 || System.Text.Encoding.ASCII.GetString(headerBytes) != "%PDF-")
            {
                DeletePhysicalUploadFile(audioFilePath);
                ModelState.AddModelError("PdfFile", "The uploaded file is not a valid PDF document.");
                return View();
            }
            stream.Position = 0;

            var pageTexts = await _pdfExtractorService.ExtractTextFromStreamAsync(stream);

            foreach (var pageText in pageTexts)
            {
                if (string.IsNullOrWhiteSpace(pageText.Value))
                    continue;

                Passage? passage = null;
                if (moduleType == ExamModuleType.Reading || pageText.Value.Length > 120)
                {
                    passage = new Passage($"{title} - Page {pageText.Key}", pageText.Value);
                    _context.Passages.Add(passage);
                }

                var generatedQuestions = await _aiQuestionGeneratorService
                    .GenerateQuestionsFromTextAsync(pageText.Value, pageText.Key);

                foreach (var q in generatedQuestions)
                {
                    var questionType = Enum.TryParse<QuestionType>(q.QuestionType, true, out var parsedType)
                        ? parsedType
                        : QuestionType.MultipleChoice;

                    if (moduleType == ExamModuleType.Speaking)
                    {
                        questionType = QuestionType.SpeakingPrompt;
                    }
                    else if (moduleType == ExamModuleType.Writing)
                    {
                        questionType = QuestionType.Essay;
                    }

                    var question = new Question(
                        exam.Id,
                        questionType,
                        q.PromptText,
                        q.CorrectAnswer,
                        passageId: passage?.Id,
                        optionsJson: q.OptionsJson,
                        explanation: q.Explanation,
                        sourcePageNumber: pageText.Key,
                        sourceSnippet: pageText.Value.Length > 500
                            ? pageText.Value[..500]
                            : pageText.Value);

                    exam.AddQuestion(question);
                }
            }

            if (exam.Questions.Count == 0)
            {
                DeletePhysicalUploadFile(audioFilePath);
                ModelState.AddModelError("", "No questions could be generated from this PDF. Check that the PDF contains selectable text and your AI provider is configured.");
                return View();
            }
        }
        catch (Exception ex)
        {
            DeletePhysicalUploadFile(audioFilePath);
            _logger.LogError(ex, "Failed to process PDF upload");
            ModelState.AddModelError("", "Failed to process the PDF file. Please verify the PDF and AI configuration and try again.");
            return View();
        }

        _context.Exams.Add(exam);
        await _context.SaveChangesAsync(ct);

        return RedirectToAction(nameof(Review), new { examId = exam.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Review(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
                .ThenInclude(q => q.Passage)
            .FirstOrDefaultAsync(e => e.Id == examId, ct);

        if (exam == null)
            return NotFound();

        return View(exam);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateQuestions(
        Guid examId,
        [FromBody] List<QuestionUpdateDto> questions,
        CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId, ct);

        if (exam == null)
            return NotFound();

        foreach (var dto in questions)
        {
            if (!IsValidOptionsJson(dto.OptionsJson))
            {
                return BadRequest(new { error = $"Invalid Options JSON for question {dto.QuestionId}. Must be a JSON array of strings like [\"A\",\"B\",\"C\"]." });
            }

            var question = exam.Questions.FirstOrDefault(q => q.Id == dto.QuestionId);
            if (question != null)
            {
                question.UpdateQuestionDetails(
                    dto.PromptText,
                    string.IsNullOrWhiteSpace(dto.OptionsJson) ? null : dto.OptionsJson.Trim(),
                    dto.CorrectAnswer,
                    dto.Explanation);
            }
        }

        await _context.SaveChangesAsync(ct);
        return Json(new { success = true });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddQuestion(
        Guid examId,
        QuestionType questionType,
        string promptText,
        string correctAnswer,
        string? optionsJson,
        string? explanation,
        CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId, ct);

        if (exam == null)
            return NotFound();

        if (!IsValidOptionsJson(optionsJson))
        {
            TempData["ErrorMessage"] = "Options JSON must be a valid JSON array of strings, e.g. [\"Option A\",\"Option B\"].";
            return RedirectToAction(nameof(Review), new { examId });
        }

        var existingPassageId = exam.Questions.FirstOrDefault(q => q.PassageId != null)?.PassageId;

        var question = new Question(
            exam.Id,
            questionType,
            promptText,
            correctAnswer,
            passageId: existingPassageId,
            optionsJson: string.IsNullOrWhiteSpace(optionsJson) ? null : optionsJson.Trim(),
            explanation: explanation,
            sourcePageNumber: 1);

        _context.Questions.Add(question);
        await _context.SaveChangesAsync(ct);

        TempData["StatusMessage"] = "Question added successfully.";
        return RedirectToAction(nameof(Review), new { examId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQuestion(Guid questionId, Guid examId, CancellationToken ct)
    {
        var question = await _context.Questions.FindAsync(new object[] { questionId }, ct);
        if (question != null)
        {
            var hasSubmittedAnswers = await _context.UserAnswers.AnyAsync(ua => ua.QuestionId == questionId, ct);
            if (hasSubmittedAnswers)
            {
                TempData["ErrorMessage"] = "Cannot delete this question because students have already submitted answers for it. Unpublish the exam instead if you want to retire it.";
                return RedirectToAction(nameof(Review), new { examId });
            }

            var passageId = question.PassageId;
            _context.Questions.Remove(question);
            await _context.SaveChangesAsync(ct);

            if (passageId.HasValue)
            {
                var passageStillUsed = await _context.Questions.AnyAsync(q => q.PassageId == passageId.Value, ct);
                if (!passageStillUsed)
                {
                    var orphanPassage = await _context.Passages.FindAsync(new object[] { passageId.Value }, ct);
                    if (orphanPassage != null)
                    {
                        _context.Passages.Remove(orphanPassage);
                        await _context.SaveChangesAsync(ct);
                    }
                }
            }

            TempData["StatusMessage"] = "Question deleted.";
        }

        return RedirectToAction(nameof(Review), new { examId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxAudioBytes)]
    public async Task<IActionResult> UploadExamAudio(Guid examId, IFormFile audioFile, CancellationToken ct)
    {
        var exam = await _context.Exams.FindAsync(new object[] { examId }, ct);
        if (exam == null) return NotFound();

        if (audioFile != null && audioFile.Length > 0)
        {
            var (audioPath, error) = await SaveExamAudioAsync(audioFile, ct);
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction(nameof(Review), new { examId });
            }

            var oldPath = exam.AudioFilePath;
            exam.SetAudioFilePath(audioPath);
            await _context.SaveChangesAsync(ct);
            DeletePhysicalUploadFile(oldPath);
            TempData["StatusMessage"] = "Listening audio track updated.";
        }

        return RedirectToAction(nameof(Review), new { examId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Publish(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams.FindAsync(new object[] { examId }, ct);
        if (exam == null)
            return NotFound();

        exam.Publish();
        await _context.SaveChangesAsync(ct);

        return Json(new { success = true });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unpublish(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams.FindAsync(new object[] { examId }, ct);
        if (exam == null)
            return NotFound();

        exam.Unpublish();
        await _context.SaveChangesAsync(ct);

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .Include(e => e.ExamResults)
                .ThenInclude(er => er.UserAnswers)
            .FirstOrDefaultAsync(e => e.Id == examId, ct);

        if (exam != null)
        {
            var examAudioPath = exam.AudioFilePath;
            var studentAudioPaths = exam.ExamResults
                .SelectMany(er => er.UserAnswers)
                .Where(ua => !string.IsNullOrWhiteSpace(ua.AudioFilePath))
                .Select(ua => ua.AudioFilePath!)
                .ToList();

            var passageIds = exam.Questions
                .Where(q => q.PassageId.HasValue)
                .Select(q => q.PassageId!.Value)
                .Distinct()
                .ToList();

            // Remove UserAnswers first to avoid DeleteBehavior.Restrict FK violation with Questions
            var userAnswers = exam.ExamResults.SelectMany(er => er.UserAnswers).ToList();
            if (userAnswers.Count > 0)
            {
                _context.UserAnswers.RemoveRange(userAnswers);
            }

            _context.Exams.Remove(exam);
            await _context.SaveChangesAsync(ct);

            // Clean up orphaned passages
            foreach (var passageId in passageIds)
            {
                var stillReferenced = await _context.Questions.AnyAsync(q => q.PassageId == passageId, ct);
                if (!stillReferenced)
                {
                    var passage = await _context.Passages.FindAsync(new object[] { passageId }, ct);
                    if (passage != null)
                    {
                        _context.Passages.Remove(passage);
                    }
                }
            }
            await _context.SaveChangesAsync(ct);

            // Clean up uploaded files from disk
            DeletePhysicalUploadFile(examAudioPath);
            foreach (var audioPath in studentAudioPaths)
            {
                DeletePhysicalUploadFile(audioPath);
            }
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Submissions(Guid? examId, int page = 1, CancellationToken ct = default)
    {
        const int pageSize = 25;
        page = Math.Max(1, page);

        var query = _context.ExamResults
            .Include(r => r.Exam)
            .Include(r => r.UserAnswers)
                .ThenInclude(ua => ua.Question)
            .AsQueryable();

        if (examId.HasValue)
        {
            query = query.Where(r => r.ExamId == examId.Value);
        }

        var results = await query
            .OrderByDescending(r => r.CompletedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return View(results);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GradeAnswer(
        Guid userAnswerId,
        decimal scoreObtained,
        bool isCorrect,
        string? feedback,
        CancellationToken ct)
    {
        var userAnswer = await _context.UserAnswers
            .Include(ua => ua.ExamResult)
                .ThenInclude(er => er.UserAnswers)
            .FirstOrDefaultAsync(ua => ua.Id == userAnswerId, ct);

        if (userAnswer == null) return NotFound();

        userAnswer.SetGrading(isCorrect, Math.Clamp(scoreObtained, 0m, 10m), feedback);
        // Preserve the student's original CompletedAt submission timestamp when regrading
        userAnswer.ExamResult.CalculateFinalScoreAndBand(updateCompletedAt: false);

        await _context.SaveChangesAsync(ct);

        return RedirectToAction(nameof(Submissions), new { examId = userAnswer.ExamResult.ExamId });
    }

    private static bool IsValidOptionsJson(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson))
            return true;

        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(optionsJson);
            return parsed != null;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<(string? FilePath, string? Error)> SaveExamAudioAsync(IFormFile audioFile, CancellationToken ct)
    {
        if (audioFile.Length > MaxAudioBytes)
        {
            return (null, "Audio file exceeds the 25 MB maximum size limit.");
        }

        var ext = Path.GetExtension(audioFile.FileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedAudioExtensions.Contains(ext))
        {
            return (null, "Unsupported audio format. Allowed formats: .mp3, .wav, .ogg, .m4a, .webm.");
        }

        if (!string.IsNullOrWhiteSpace(audioFile.ContentType) &&
            !audioFile.ContentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "Invalid MIME content type for audio upload.");
        }

        var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "exam-audio");
        Directory.CreateDirectory(uploadsFolder);

        var safeFileName = $"{Guid.NewGuid()}{ext.ToLowerInvariant()}";
        var filePath = Path.Combine(uploadsFolder, safeFileName);

        await using var stream = new FileStream(filePath, FileMode.Create);
        await audioFile.CopyToAsync(stream, ct);

        return ($"/uploads/exam-audio/{safeFileName}", null);
    }

    private void DeletePhysicalUploadFile(string? relativeUrl)
    {
        if (string.IsNullOrWhiteSpace(relativeUrl) || !relativeUrl.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var webRoot = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
            var fullPath = Path.GetFullPath(Path.Combine(webRoot, relativeUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
            var uploadsRoot = Path.GetFullPath(Path.Combine(webRoot, "uploads"));

            if (fullPath.StartsWith(uploadsRoot, StringComparison.Ordinal) && System.IO.File.Exists(fullPath))
            {
                System.IO.File.Delete(fullPath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete uploaded file {RelativeUrl}", relativeUrl);
        }
    }
}

public class QuestionUpdateDto
{
    public Guid QuestionId { get; set; }
    public string PromptText { get; set; } = string.Empty;
    public string? OptionsJson { get; set; }
    public string CorrectAnswer { get; set; } = string.Empty;
    public string? Explanation { get; set; }
}
