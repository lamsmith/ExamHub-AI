using Microsoft.AspNetCore.Mvc;

namespace ExamHub.Web.Areas.Student.Controllers;

[Area("Student")]
public class HomeController : Controller
{
    public IActionResult Index()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            if (User.IsInRole("Admin") && !User.IsInRole("Student"))
            {
                return RedirectToAction("Index", "Dashboard", new { area = "Admin" });
            }

            if (User.IsInRole("Tutor") && !User.IsInRole("Student"))
            {
                return RedirectToAction("Index", "Document", new { area = "Tutor" });
            }
        }

        return RedirectToAction("Index", "Exam");
    }
}
