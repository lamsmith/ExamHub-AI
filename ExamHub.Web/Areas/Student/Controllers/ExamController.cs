using System.Text.Json;
using ExamHub.Domain.Entities;
using ExamHub.Infrastructure.Persistence;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamHub.Web.Areas.Student.Controllers;

[Area("Student")]
[Authorize(Roles = "Student")]
public class ExamController : Controller
{
    private const long MaxStudentAudioBytes = 15 * 1024 * 1024; // 15 MB
    private const int MaxSaveProgressBytes = 100 * 1024; // 100 KB
    private static readonly HashSet<string> AllowedAudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".webm", ".mp3", ".wav", ".ogg", ".m4a"
    };

    private readonly ApplicationDbContext _context;
    private readonly IExamEvaluationService _evaluationService;
    private readonly ISpacedRepetitionService _spacedRepetitionService;
    private readonly UserManager<IdentityUser> _userManager;
    private readonly ILogger<ExamController> _logger;

    public ExamController(
        ApplicationDbContext context,
        IExamEvaluationService evaluationService,
        ISpacedRepetitionService spacedRepetitionService,
        UserManager<IdentityUser> userManager,
        ILogger<ExamController> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _evaluationService = evaluationService ?? throw new ArgumentNullException(nameof(evaluationService));
        _spacedRepetitionService = spacedRepetitionService ?? throw new ArgumentNullException(nameof(spacedRepetitionService));
        _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [HttpGet]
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
    public async Task<IActionResult> History(int page = 1, CancellationToken ct = default)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        const int pageSize = 25;
        page = Math.Max(1, page);

        var results = await _context.ExamResults
            .AsNoTracking()
            .Include(r => r.Exam)
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CompletedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return View(results);
    }

    [HttpGet]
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
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveProgress([FromQuery] Guid examId, [FromBody] Dictionary<string, string>? answers, CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();
        if (examId == Guid.Empty) return BadRequest();

        var sanitized = answers ?? new Dictionary<string, string>();
        // Serialize with System.Text.Json default JavaScriptEncoder (escapes <, >, & safely)
        var serialized = JsonSerializer.Serialize(sanitized);
        if (serialized.Length > MaxSaveProgressBytes)
        {
            return BadRequest(new { error = "Payload exceeds maximum allowed size." });
        }

        HttpContext.Session.SetString($"exam_{examId}_answers", serialized);
        return Json(new { success = true });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(
        Guid examId,
        Dictionary<Guid, string>? answers,
        CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var isPublished = await _context.Exams.AnyAsync(e => e.Id == examId && e.IsPublished, ct);
        if (!isPublished) return NotFound();

        answers ??= new Dictionary<Guid, string>();

        var examResult = await _evaluationService.EvaluateAndSaveAsync(userId, examId, answers);

        var questionResults = examResult.UserAnswers.ToDictionary(
            ua => ua.QuestionId,
            ua => ua.IsCorrect ?? false);

        await _spacedRepetitionService.AddIncorrectAnswersAsync(userId, examId, questionResults);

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

        // Prevent IDOR: only the owning student, a Tutor, or an Admin may view this result
        if (!string.Equals(result.UserId, currentUserId, StringComparison.Ordinal)
            && !User.IsInRole("Tutor")
            && !User.IsInRole("Admin"))
        {
            return Forbid();
        }

        return View(result);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxStudentAudioBytes)]
    public async Task<IActionResult> UploadAudio(IFormFile audio, Guid questionId, CancellationToken ct)
    {
        if (audio == null || audio.Length == 0)
        {
            return BadRequest(new { error = "No audio file provided." });
        }

        if (audio.Length > MaxStudentAudioBytes)
        {
            return BadRequest(new { error = "Audio file exceeds the 15 MB limit." });
        }

        var ext = Path.GetExtension(audio.FileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedAudioExtensions.Contains(ext))
        {
            return BadRequest(new { error = "Unsupported audio format. Allowed: .webm, .mp3, .wav, .ogg, .m4a." });
        }

        if (!string.IsNullOrWhiteSpace(audio.ContentType) && !audio.ContentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { error = "Invalid content type for audio upload." });
        }

        var questionExists = await _context.Questions.AnyAsync(q => q.Id == questionId && q.Exam.IsPublished, ct);
        if (!questionExists)
        {
            return NotFound(new { error = "Question not found." });
        }

        var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "audio");
        Directory.CreateDirectory(uploadsFolder);

        var safeFileName = $"{Guid.NewGuid()}_{questionId}{ext.ToLowerInvariant()}";
        var filePath = Path.Combine(uploadsFolder, safeFileName);

        await using var stream = new FileStream(filePath, FileMode.Create);
        await audio.CopyToAsync(stream, ct);

        var relativePath = $"/uploads/audio/{safeFileName}";
        return Json(new { filePath = relativePath });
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
            // Re-serialize with default encoder which escapes <, >, & as \u003C, \u003E, \u0026
            return JsonSerializer.Serialize(dict);
        }
        catch
        {
            return "{}";
        }
    }
}
