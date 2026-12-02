using System.Text.Json;
using ExamHub.Domain.Entities;
using ExamHub.Infrastructure.Persistence;
using ExamHub.Infrastructure.Services;
using ExamHub.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamHub.Web.Areas.Student.Controllers;

[Area("Student")]
[Authorize]
public class ExamController : Controller
{
    private const long MaxStudentAudioBytes = 15 * 1024 * 1024; // 15 MB
    private const int MaxSaveProgressBytes = 100 * 1024; // 100 KB
    private const int MaxSubmitPayloadBytes = 512 * 1024; // 512 KB

    private readonly ApplicationDbContext _context;
    private readonly IExamEvaluationService _evaluationService;
    private readonly ISpacedRepetitionService _spacedRepetitionService;
    private readonly UserManager<IdentityUser> _userManager;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<ExamController> _logger;

    public ExamController(
        ApplicationDbContext context,
        IExamEvaluationService evaluationService,
        ISpacedRepetitionService spacedRepetitionService,
        UserManager<IdentityUser> userManager,
        IWebHostEnvironment env,
        ILogger<ExamController> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _evaluationService = evaluationService ?? throw new ArgumentNullException(nameof(evaluationService));
        _spacedRepetitionService = spacedRepetitionService ?? throw new ArgumentNullException(nameof(spacedRepetitionService));
        _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
        _env = env ?? throw new ArgumentNullException(nameof(env));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [HttpGet]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var exams = await _context.Exams
            .Include(e => e.Questions)
            .Where(e => e.IsPublished)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);

        return View(exams);
    }

    [HttpGet]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> History(int page = 1, CancellationToken ct = default)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        const int pageSize = 20;
        page = Math.Max(1, page);

        var results = await _context.ExamResults
            .AsNoTracking()
            .Include(r => r.Exam)
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CompletedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        ViewBag.CurrentPage = page;
        ViewBag.HasNextPage = results.Count > pageSize;

        return View(results.Take(pageSize).ToList());
    }

    [HttpGet]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> TakeGeneral(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId && e.IsPublished, ct);

        if (exam == null) return NotFound();

        ViewBag.SavedAnswersJson = GetSafeSavedAnswersJson(examId);
        return View(exam);
    }

    [HttpGet]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> TakeReading(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
                .ThenInclude(q => q.Passage)
            .FirstOrDefaultAsync(e => e.Id == examId && e.IsPublished, ct);

        if (exam == null) return NotFound();

        ViewBag.SavedAnswersJson = GetSafeSavedAnswersJson(examId);
        return View(exam);
    }

    [HttpGet]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> TakeListening(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId && e.IsPublished, ct);

        if (exam == null) return NotFound();

        ViewBag.SavedAnswersJson = GetSafeSavedAnswersJson(examId);
        return View(exam);
    }

    [HttpGet]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> TakeSpeaking(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId && e.IsPublished, ct);

        if (exam == null) return NotFound();

        ViewBag.SavedAnswersJson = GetSafeSavedAnswersJson(examId);
        return View(exam);
    }

    [HttpPost]
    [Authorize(Roles = "Student")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxSaveProgressBytes)]
    public IActionResult SaveProgress([FromQuery] Guid examId, [FromBody] Dictionary<string, string>? answers)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();
        if (examId == Guid.Empty) return BadRequest();

        var sanitized = answers ?? new Dictionary<string, string>();
        var serialized = JsonSerializer.Serialize(sanitized);
        if (serialized.Length > MaxSaveProgressBytes)
        {
            return BadRequest(new { error = "Payload exceeds maximum allowed size." });
        }

        HttpContext.Session.SetString($"exam_{examId}_answers", serialized);
        return Json(new { success = true });
    }

    [HttpPost]
    [Authorize(Roles = "Student")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxSubmitPayloadBytes)]
    public async Task<IActionResult> Submit(
        Guid examId,
        Dictionary<string, string>? answers,
        CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var isPublished = await _context.Exams.AnyAsync(e => e.Id == examId && e.IsPublished, ct);
        if (!isPublished) return NotFound();

        // Parse dictionary keys safely so empty or malformed answer keys never trigger model-binding 500 errors
        var parsedAnswers = new Dictionary<Guid, string>();
        if (answers != null)
        {
            foreach (var kvp in answers)
            {
                if (Guid.TryParse(kvp.Key, out var questionGuid))
                {
                    parsedAnswers[questionGuid] = kvp.Value ?? string.Empty;
                }
            }
        }

        var examResult = await _evaluationService.EvaluateAndSaveAsync(userId, examId, parsedAnswers);

        // Only send explicitly graded incorrect answers (IsCorrect == false) to Mistake Vault — never Pending Review (null)
        var explicitlyGradedResults = examResult.UserAnswers
            .Where(ua => ua.IsCorrect.HasValue)
            .ToDictionary(ua => ua.QuestionId, ua => ua.IsCorrect!.Value);

        if (explicitlyGradedResults.Count > 0)
        {
            await _spacedRepetitionService.AddIncorrectAnswersAsync(userId, examId, explicitlyGradedResults);
        }

        HttpContext.Session.Remove($"exam_{examId}_answers");

        return RedirectToAction(nameof(Result), new { resultId = examResult.Id });
    }

    [HttpGet]
    [Authorize(Roles = "Student,Tutor,Admin")]
    public async Task<IActionResult> Result(Guid resultId, CancellationToken ct)
    {
        var currentUserId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(currentUserId)) return Unauthorized();

        var result = await _context.ExamResults
            .Include(r => r.Exam)
            .Include(r => r.UserAnswers)
                .ThenInclude(ua => ua.Question)
            .FirstOrDefaultAsync(r => r.Id == resultId, ct);

        if (result == null) return NotFound();

        if (!string.Equals(result.UserId, currentUserId, StringComparison.Ordinal)
            && !User.IsInRole("Tutor")
            && !User.IsInRole("Admin"))
        {
            return Forbid();
        }

        return View(result);
    }

    [HttpPost]
    [Authorize(Roles = "Student")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxStudentAudioBytes)]
    public async Task<IActionResult> UploadAudio(IFormFile audio, Guid questionId, CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var (isValid, errorMsg, ext, _) = await AudioUploadValidator.ValidateAsync(audio, MaxStudentAudioBytes, ct);
        if (!isValid)
        {
            return BadRequest(new { error = errorMsg });
        }

        var questionExists = await _context.Questions.AnyAsync(q => q.Id == questionId && q.Exam.IsPublished, ct);
        if (!questionExists)
        {
            return NotFound(new { error = "Question not found." });
        }

        // Store outside wwwroot under App_Data/uploads/audio so files are never publicly accessible without auth
        var uploadsFolder = Path.Combine(_env.ContentRootPath, "App_Data", "uploads", "audio");
        Directory.CreateDirectory(uploadsFolder);

        var safeFileName = $"{Guid.NewGuid()}_{questionId}{ext}";
        var filePath = Path.Combine(uploadsFolder, safeFileName);

        await using var stream = new FileStream(filePath, FileMode.Create);
        await audio.CopyToAsync(stream, ct);

        // Track uploaded filename in session so student can preview before Submit persists UserAnswer
        var sessionKey = $"uploaded_audio_{safeFileName}";
        HttpContext.Session.SetString(sessionKey, userId);

        var authorizedUrl = Url.Action(nameof(Audio), "Exam", new { area = "Student", fileName = safeFileName })!;
        return Json(new { filePath = authorizedUrl });
    }

    [HttpGet]
    [Authorize(Roles = "Student,Tutor,Admin")]
    public async Task<IActionResult> Audio(string fileName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
        {
            return BadRequest();
        }

        var ext = Path.GetExtension(fileName);
        if (!AudioUploadValidator.AllowedExtensionsToMime.TryGetValue(ext, out var mimeType))
        {
            return NotFound();
        }

        var currentUserId = _userManager.GetUserId(User);
        var isPrivileged = User.IsInRole("Tutor") || User.IsInRole("Admin");

        if (!isPrivileged)
        {
            var expectedUrl = $"/Student/Exam/Audio?fileName={Uri.EscapeDataString(fileName)}";
            var altUrl = $"/Student/Exam/Audio/{fileName}";
            var sessionOwner = HttpContext.Session.GetString($"uploaded_audio_{fileName}");

            var isOwner = string.Equals(sessionOwner, currentUserId, StringComparison.Ordinal) ||
                          await _context.UserAnswers.AnyAsync(
                              ua => ua.ExamResult.UserId == currentUserId &&
                                    ua.AudioFilePath != null &&
                                    (ua.AudioFilePath == expectedUrl || ua.AudioFilePath == altUrl || ua.AudioFilePath.EndsWith(fileName)),
                              ct);

            if (!isOwner) return Forbid();
        }

        var fullPath = Path.Combine(_env.ContentRootPath, "App_Data", "uploads", "audio", fileName);
        if (!System.IO.File.Exists(fullPath)) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(fullPath, mimeType, enableRangeProcessing: true);
    }

    [HttpGet]
    [Authorize(Roles = "Student,Tutor,Admin")]
    public async Task<IActionResult> ListeningAudio(Guid examId, CancellationToken ct)
    {
        var isPrivileged = User.IsInRole("Tutor") || User.IsInRole("Admin");
        var exam = await _context.Exams.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == examId && (e.IsPublished || isPrivileged), ct);

        if (exam == null || string.IsNullOrWhiteSpace(exam.AudioFilePath)) return NotFound();

        var fileName = Path.GetFileName(exam.AudioFilePath);
        if (string.IsNullOrWhiteSpace(fileName) || !AudioUploadValidator.AllowedExtensionsToMime.TryGetValue(Path.GetExtension(fileName), out var mimeType))
        {
            return NotFound();
        }

        var fullPath = Path.Combine(_env.ContentRootPath, "App_Data", "uploads", "exam-audio", fileName);
        if (!System.IO.File.Exists(fullPath)) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(fullPath, mimeType, enableRangeProcessing: true);
    }

    private string GetSafeSavedAnswersJson(Guid examId)
    {
        var raw = HttpContext.Session.GetString($"exam_{examId}_answers");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "{}";
        }

        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new Dictionary<string, string>();
            return JsonSerializer.Serialize(dict);
        }
        catch
        {
            return "{}";
        }
    }
}
