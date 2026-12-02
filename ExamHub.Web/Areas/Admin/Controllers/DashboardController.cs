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
    private static readonly HashSet<string> AllowedRoles = new(StringComparer.Ordinal)
    {
        "Admin", "Tutor", "Student"
    };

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
        // Batch load users and roles in 2 queries instead of N+1 GetRolesAsync calls
        var users = await _context.Users.AsNoTracking()
            .Select(u => new { u.Id, Email = u.Email ?? u.UserName ?? "Unknown" })
            .ToListAsync(ct);

        var roleAssignments = await (
            from ur in _context.UserRoles.AsNoTracking()
            join r in _context.Roles.AsNoTracking() on ur.RoleId equals r.Id
            select new { ur.UserId, RoleName = r.Name ?? string.Empty }
        ).ToListAsync(ct);

        var rolesByUserId = roleAssignments
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RoleName).ToList());

        var userRoles = users.Select(u => new AdminUserViewModel
        {
            UserId = u.Id,
            Email = u.Email,
            Roles = rolesByUserId.TryGetValue(u.Id, out var r) ? r : new List<string>()
        }).ToList();

        var exams = await _context.Exams.AsNoTracking()
            .Include(e => e.Questions)
            .Include(e => e.ExamResults)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);

        var results = await _context.ExamResults.AsNoTracking()
            .Select(r => new { r.TotalScore, r.MaxScore })
            .ToListAsync(ct);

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
        if (string.IsNullOrWhiteSpace(role) || !AllowedRoles.Contains(role))
        {
            TempData["ErrorMessage"] = "Invalid role requested.";
            return RedirectToAction(nameof(Index));
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return NotFound();

        if (!await _roleManager.RoleExistsAsync(role))
        {
            await _roleManager.CreateAsync(new IdentityRole(role));
        }

        if (await _userManager.IsInRoleAsync(user, role))
        {
            if (role == "Admin")
            {
                var admins = await _userManager.GetUsersInRoleAsync("Admin");
                if (admins.Count <= 1)
                {
                    TempData["ErrorMessage"] = "Cannot remove the Admin role from the last remaining administrator.";
                    return RedirectToAction(nameof(Index));
                }
            }

            await _userManager.RemoveFromRoleAsync(user, role);
            TempData["StatusMessage"] = $"Removed {role} role from {user.Email}.";
        }
        else
        {
            await _userManager.AddToRoleAsync(user, role);
            TempData["StatusMessage"] = $"Assigned {role} role to {user.Email}.";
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
