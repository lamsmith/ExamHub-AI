using ExamHub.Domain.Entities;
using ExamHub.Infrastructure.Persistence;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamHub.Web.Areas.Student.Controllers;

[Area("Student")]
[Authorize]
public class ExamController : Controller
{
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
    public async Task<IActionResult> History(CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var results = await _context.ExamResults
            .Include(r => r.Exam)
            .Include(r => r.UserAnswers)
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CompletedAt)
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

        ViewBag.SavedAnswersJson = HttpContext.Session.GetString($"exam_{examId}_answers") ?? "{}";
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

        ViewBag.SavedAnswersJson = HttpContext.Session.GetString($"exam_{examId}_answers") ?? "{}";
        return View(exam);
    }

    [HttpGet]
    public async Task<IActionResult> TakeListening(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId && e.IsPublished, ct);

        if (exam == null) return NotFound();

        ViewBag.SavedAnswersJson = HttpContext.Session.GetString($"exam_{examId}_answers") ?? "{}";
        return View(exam);
    }

    [HttpGet]
    public async Task<IActionResult> TakeSpeaking(Guid examId, CancellationToken ct)
    {
        var exam = await _context.Exams
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == examId && e.IsPublished, ct);

        if (exam == null) return NotFound();

        ViewBag.SavedAnswersJson = HttpContext.Session.GetString($"exam_{examId}_answers") ?? "{}";
        return View(exam);
    }

    [HttpPost]
    public async Task<IActionResult> SaveProgress(CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(ct);

        var examIdStr = Request.Query["examId"].FirstOrDefault();
        if (Guid.TryParse(examIdStr, out var examId))
        {
            HttpContext.Session.SetString($"exam_{examId}_answers", body);
        }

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
    public async Task<IActionResult> Result(Guid resultId, CancellationToken ct)
    {
        var result = await _context.ExamResults
            .Include(r => r.Exam)
            .Include(r => r.UserAnswers)
                .ThenInclude(ua => ua.Question)
            .FirstOrDefaultAsync(r => r.Id == resultId, ct);

        if (result == null) return NotFound();

        return View(result);
    }

    [HttpPost]
    public async Task<IActionResult> UploadAudio(IFormFile audio, Guid questionId, CancellationToken ct)
    {
        if (audio == null || audio.Length == 0)
        {
            return Json(new { error = "No audio file provided" });
        }

        var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "audio");
        Directory.CreateDirectory(uploadsFolder);

        var fileName = $"{Guid.NewGuid()}_{questionId}.webm";
        var filePath = Path.Combine(uploadsFolder, fileName);

        await using var stream = new FileStream(filePath, FileMode.Create);
        await audio.CopyToAsync(stream, ct);

        var relativePath = $"/uploads/audio/{fileName}";
        return Json(new { filePath = relativePath });
    }
}
