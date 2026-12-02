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
public class MistakeVaultController : Controller
{
    private readonly ApplicationDbContext _context;
    private readonly ISpacedRepetitionService _spacedRepetitionService;
    private readonly UserManager<IdentityUser> _userManager;
    private readonly ILogger<MistakeVaultController> _logger;

    public MistakeVaultController(
        ApplicationDbContext context,
        ISpacedRepetitionService spacedRepetitionService,
        UserManager<IdentityUser> userManager,
        ILogger<MistakeVaultController> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _spacedRepetitionService = spacedRepetitionService ?? throw new ArgumentNullException(nameof(spacedRepetitionService));
        _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var overdueItems = await _spacedRepetitionService.GetOverdueItemsAsync(userId);
        var allItems = await _spacedRepetitionService.GetAllUserItemsAsync(userId);

        ViewBag.TotalItemsCount = allItems.Count;
        ViewBag.MasteredCount = allItems.Count(i => i.IsMastered);
        ViewBag.ScheduledLaterCount = allItems.Count(i => !i.IsMastered && i.NextReviewDate > DateTime.UtcNow);
        ViewBag.ScheduledItems = allItems.Where(i => !i.IsMastered && i.NextReviewDate > DateTime.UtcNow).ToList();

        return View(overdueItems);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckAnswer(Guid questionId, string submittedAnswer, CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var item = await _context.MistakeVaultItems
            .Include(m => m.Question)
            .FirstOrDefaultAsync(m => m.UserId == userId && m.QuestionId == questionId, ct);

        if (item == null) return NotFound();

        var isCorrect = string.Equals(
            item.Question.CorrectAnswer.Trim(),
            (submittedAnswer ?? string.Empty).Trim(),
            StringComparison.OrdinalIgnoreCase);

        await _spacedRepetitionService.ReviewItemAsync(userId, questionId, isCorrect);

        return Json(new
        {
            success = true,
            isCorrect,
            correctAnswer = item.Question.CorrectAnswer,
            explanation = item.Question.Explanation ?? string.Empty
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Review(Guid questionId, bool isCorrect, CancellationToken ct)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var item = await _context.MistakeVaultItems
            .Include(m => m.Question)
            .FirstOrDefaultAsync(m => m.UserId == userId && m.QuestionId == questionId, ct);

        if (item == null) return NotFound();

        await _spacedRepetitionService.ReviewItemAsync(userId, questionId, isCorrect);

        return Json(new
        {
            success = true,
            isCorrect,
            correctAnswer = item.Question.CorrectAnswer,
            explanation = item.Question.Explanation ?? string.Empty
        });
    }
}
