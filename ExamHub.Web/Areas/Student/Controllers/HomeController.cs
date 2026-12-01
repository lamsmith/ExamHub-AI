using Microsoft.AspNetCore.Mvc;

namespace ExamHub.Web.Areas.Student.Controllers;

[Area("Student")]
public class HomeController : Controller
{
    public IActionResult Index()
    {
        return RedirectToAction("Index", "Exam");
    }
}
