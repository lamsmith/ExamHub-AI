using ExamHub.Domain.Entities;
using ExamHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamHub.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class DashboardController : Controller
{
    private readonly ApplicationDbContext _context;
    private readonly UserManager<IdentityUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;

    public DashboardController(
        ApplicationDbContext context,
        UserManager<IdentityUser> userManager,
        RoleManager<IdentityRole> roleManager)
    {
        _context = context;
        _userManager = userManager;
        _roleManager = roleManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var users = await _userManager.Users.ToListAsync(ct);
        var userRoles = new List<AdminUserViewModel>();

        foreach (var user in users)
        {
            var roles = await _userManager.GetRolesAsync(user);
            userRoles.Add(new AdminUserViewModel
            {
                UserId = user.Id,
                Email = user.Email ?? user.UserName ?? "Unknown",
                Roles = roles.ToList()
            });
        }

        var exams = await _context.Exams
            .Include(e => e.Questions)
            .Include(e => e.ExamResults)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);

        var results = await _context.ExamResults.ToListAsync(ct);
        var mistakeItemsCount = await _context.MistakeVaultItems.CountAsync(ct);

        var model = new AdminDashboardViewModel
        {
            Users = userRoles,
            Exams = exams,
            TotalSubmissions = results.Count,
            TotalMistakeVaultItems = mistakeItemsCount,
            AveragePercentage = results.Any()
                ? results.Average(r => r.MaxScore > 0 ? (double)(r.TotalScore / r.MaxScore * 100m) : 0.0)
                : 0.0
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleRole(string userId, string role)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return NotFound();

        if (!await _roleManager.RoleExistsAsync(role))
        {
            await _roleManager.CreateAsync(new IdentityRole(role));
        }

        if (await _userManager.IsInRoleAsync(user, role))
        {
            await _userManager.RemoveFromRoleAsync(user, role);
        }
        else
        {
            await _userManager.AddToRoleAsync(user, role);
        }

        return RedirectToAction(nameof(Index));
    }
}

public class AdminDashboardViewModel
{
    public List<AdminUserViewModel> Users { get; set; } = new();
    public List<Exam> Exams { get; set; } = new();
    public int TotalSubmissions { get; set; }
    public int TotalMistakeVaultItems { get; set; }
    public double AveragePercentage { get; set; }
}

public class AdminUserViewModel
{
    public string UserId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public List<string> Roles { get; set; } = new();
}
