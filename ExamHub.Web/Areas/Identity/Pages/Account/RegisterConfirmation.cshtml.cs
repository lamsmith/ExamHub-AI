using System.Text;
using System.Text.Encodings.Web;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace ExamHub.Web.Areas.Identity.Pages.Account;

[AllowAnonymous]
public class RegisterConfirmationModel : PageModel
{
    private readonly UserManager<IdentityUser> _userManager;
    private readonly IEmailSender _emailSender;
    private readonly IEmailOutboxService _emailService;

    public RegisterConfirmationModel(
        UserManager<IdentityUser> userManager,
        IEmailSender emailSender,
        IEmailOutboxService emailService)
    {
        _userManager = userManager;
        _emailSender = emailSender;
        _emailService = emailService;
    }

    public string Email { get; set; } = string.Empty;
    public bool IsConfirmed { get; set; }
    public bool IsSmtpConfigured { get; set; }
    public string? DeliveryError { get; set; }
    public string? FallbackConfirmUrl { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(string? email, string? returnUrl = null)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return RedirectToPage("/Index");
        }

        var user = await _userManager.FindByEmailAsync(email);
        if (user == null)
        {
            return NotFound($"Unable to load user with email '{email}'.");
        }

        Email = email;
        IsConfirmed = await _userManager.IsEmailConfirmedAsync(user);
        IsSmtpConfigured = _emailService.GetSmtpSettings().IsConfigured;
        DeliveryError = _emailService.LastDeliveryError;
        FallbackConfirmUrl = _emailService.LastConfirmationUrl;

        return Page();
    }

    public async Task<IActionResult> OnPostResendAsync(string email)
    {
        var user = await _userManager.FindByEmailAsync(email);
        if (user == null)
        {
            return NotFound();
        }

        var userId = await _userManager.GetUserIdAsync(user);
        var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

        var callbackUrl = Url.Page(
            "/Account/ConfirmEmail",
            pageHandler: null,
            values: new { area = "Identity", userId, code },
            protocol: Request.Scheme) ?? $"/Identity/Account/ConfirmEmail?userId={userId}&code={code}";

        await _emailSender.SendEmailAsync(
            email,
            "Confirm your ExamHub email address",
            $"<p>Welcome to <strong>ExamHub</strong>!</p>" +
            $"<p>Please verify your email address by clicking the link below:</p>" +
            $"<p><a href='{HtmlEncoder.Default.Encode(callbackUrl)}' style='display:inline-block;padding:10px 20px;background:#2563eb;color:#fff;text-decoration:none;border-radius:6px;font-weight:bold;'>Verify My Email Address</a></p>");

        StatusMessage = _emailService.LastDeliveryError == null
            ? $"Verification email sent to {email}. Please check your inbox (and spam folder)."
            : $"Could not send external email: {_emailService.LastDeliveryError}";

        return RedirectToPage(new { email });
    }

    public async Task<IActionResult> OnPostConfigureSmtpAndResendAsync(
        string email,
        string smtpHost,
        int smtpPort,
        string smtpUser,
        string smtpPass,
        string? fromAddress)
    {
        _emailService.UpdateSmtpSettings(new SmtpRuntimeSettings
        {
            SmtpHost = smtpHost.Trim(),
            SmtpPort = smtpPort > 0 ? smtpPort : 587,
            SmtpUser = smtpUser.Trim(),
            SmtpPass = smtpPass.Trim(),
            FromAddress = string.IsNullOrWhiteSpace(fromAddress) ? smtpUser.Trim() : fromAddress.Trim(),
            FromName = "ExamHub",
            EnableSsl = true
        });

        return await OnPostResendAsync(email);
    }
}
