using System.Text;
using System.Text.Encodings.Web;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace ExamHub.Web.Areas.Identity.Pages.Account;

[AllowAnonymous]
public class RegisterConfirmationModel : PageModel
{
    private readonly UserManager<IdentityUser> _userManager;
    private readonly IEmailOutboxService _emailService;

    public RegisterConfirmationModel(
        UserManager<IdentityUser> userManager,
        IEmailOutboxService emailService)
    {
        _userManager = userManager;
        _emailService = emailService;
    }

    public string Email { get; set; } = string.Empty;

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public string? EmailDeliveryWarning { get; set; }

    public IActionResult OnGet(string? email)
    {
        // Always return the same neutral view regardless of whether the email exists to prevent account enumeration.
        Email = email ?? string.Empty;
        return Page();
    }

    public async Task<IActionResult> OnPostResendAsync(string email)
    {
        if (!string.IsNullOrWhiteSpace(email))
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user != null && !await _userManager.IsEmailConfirmedAsync(user))
            {
                var userId = await _userManager.GetUserIdAsync(user);
                var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

                var callbackUrl = Url.Page(
                    "/Account/ConfirmEmail",
                    pageHandler: null,
                    values: new { area = "Identity", userId, code },
                    protocol: Request.Scheme) ?? $"/Identity/Account/ConfirmEmail?userId={userId}&code={code}";

                var delivery = await _emailService.SendEmailWithResultAsync(
                    email,
                    "Confirm your ExamHub email address",
                    $"<p>Welcome to <strong>ExamHub</strong>!</p>" +
                    $"<p>Please verify your email address by clicking the link below:</p>" +
                    $"<p><a href='{HtmlEncoder.Default.Encode(callbackUrl)}' style='display:inline-block;padding:10px 20px;background:#2563eb;color:#fff;text-decoration:none;border-radius:6px;font-weight:bold;'>Verify My Email Address</a></p>");

                if (!delivery.Succeeded)
                {
                    EmailDeliveryWarning = "Email delivery is currently unavailable. Please ensure SMTP settings are configured in .env on the server.";
                }
            }
        }

        // Generic response so account existence is never leaked
        StatusMessage = "If an unverified account exists for that email address, a new verification link has been sent. Please check your inbox and spam folder.";
        return RedirectToPage(new { email });
    }
}
