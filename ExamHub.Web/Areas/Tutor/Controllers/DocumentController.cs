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

        if (!pdfFile.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError("PdfFile", "Only PDF files are accepted.");
            return View();
        }

        string? audioFilePath = null;
        if (audioFile != null && audioFile.Length > 0)
        {
            audioFilePath = await SaveExamAudioAsync(audioFile, ct);
        }

        var exam = new Exam(title, description, moduleType, durationMinutes, passPercentage, audioFilePath);

        try
        {
            using var stream = new MemoryStream();
            await pdfFile.CopyToAsync(stream, ct);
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
                var fallbackQuestions = await _aiQuestionGeneratorService
                    .GenerateQuestionsFromTextAsync($"Document Title: {title}. Description: {description}", 1);

                foreach (var q in fallbackQuestions)
                {
                    var questionType = Enum.TryParse<QuestionType>(q.QuestionType, true, out var parsedType)
                        ? parsedType
                        : QuestionType.MultipleChoice;

                    exam.AddQuestion(new Question(
                        exam.Id,
                        questionType,
                        q.PromptText,
                        q.CorrectAnswer,
                        optionsJson: q.OptionsJson,
                        explanation: q.Explanation,
                        sourcePageNumber: 1,
                        sourceSnippet: description));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process PDF upload");
            ModelState.AddModelError("", "Failed to process the PDF file. Please try again.");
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
            var question = exam.Questions.FirstOrDefault(q => q.Id == dto.QuestionId);
            if (question != null)
            {
                question.UpdateQuestionDetails(
                    dto.PromptText,
                    dto.OptionsJson,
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

        var existingPassageId = exam.Questions.FirstOrDefault(q => q.PassageId != null)?.PassageId;

        var question = new Question(
            exam.Id,
            questionType,
            promptText,
            correctAnswer,
            passageId: existingPassageId,
            optionsJson: string.IsNullOrWhiteSpace(optionsJson) ? null : optionsJson,
            explanation: explanation,
            sourcePageNumber: 1);

        _context.Questions.Add(question);
        await _context.SaveChangesAsync(ct);

        return RedirectToAction(nameof(Review), new { examId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQuestion(Guid questionId, Guid examId, CancellationToken ct)
    {
        var question = await _context.Questions.FindAsync(new object[] { questionId }, ct);
        if (question != null)
        {
            _context.Questions.Remove(question);
            await _context.SaveChangesAsync(ct);
        }

        return RedirectToAction(nameof(Review), new { examId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadExamAudio(Guid examId, IFormFile audioFile, CancellationToken ct)
    {
        var exam = await _context.Exams.FindAsync(new object[] { examId }, ct);
        if (exam == null) return NotFound();

        if (audioFile != null && audioFile.Length > 0)
        {
            var audioPath = await SaveExamAudioAsync(audioFile, ct);
            exam.SetAudioFilePath(audioPath);
            await _context.SaveChangesAsync(ct);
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
            .FirstOrDefaultAsync(e => e.Id == examId, ct);

        if (exam != null)
        {
            _context.Exams.Remove(exam);
            await _context.SaveChangesAsync(ct);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Submissions(Guid? examId, CancellationToken ct)
    {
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
        userAnswer.ExamResult.CalculateFinalScoreAndBand();

        await _context.SaveChangesAsync(ct);

        return RedirectToAction(nameof(Submissions), new { examId = userAnswer.ExamResult.ExamId });
    }

    private static async Task<string> SaveExamAudioAsync(IFormFile audioFile, CancellationToken ct)
    {
        var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "exam-audio");
        Directory.CreateDirectory(uploadsFolder);

        var ext = Path.GetExtension(audioFile.FileName);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".mp3";

        var fileName = $"{Guid.NewGuid()}{ext}";
        var filePath = Path.Combine(uploadsFolder, fileName);

        await using var stream = new FileStream(filePath, FileMode.Create);
        await audioFile.CopyToAsync(stream, ct);

        return $"/uploads/exam-audio/{fileName}";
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
