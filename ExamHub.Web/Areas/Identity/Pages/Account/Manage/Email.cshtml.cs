using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Encodings.Web;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace ExamHub.Web.Areas.Identity.Pages.Account.Manage;

public class EmailModel : PageModel
{
    private readonly UserManager<IdentityUser> _userManager;
    private readonly IEmailSender _emailSender;
    private readonly IEmailOutboxService _emailService;

    public EmailModel(
        UserManager<IdentityUser> userManager,
        IEmailSender emailSender,
        IEmailOutboxService emailService)
    {
        _userManager = userManager;
        _emailSender = emailSender;
        _emailService = emailService;
    }

    public string Email { get; set; } = string.Empty;
    public bool IsEmailConfirmed { get; set; }
    public bool IsSmtpConfigured { get; set; }
    public string? DeliveryError { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public class InputModel
    {
        [Required]
        [EmailAddress]
        [Display(Name = "New Email Address")]
        public string NewEmail { get; set; } = string.Empty;
    }

    private async Task LoadAsync(IdentityUser user)
    {
        var email = await _userManager.GetEmailAsync(user) ?? string.Empty;
        Email = email;

        Input = new InputModel
        {
            NewEmail = email,
        };

        IsEmailConfirmed = await _userManager.IsEmailConfirmedAsync(user);
        IsSmtpConfigured = _emailService.GetSmtpSettings().IsConfigured;
        DeliveryError = _emailService.LastDeliveryError;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null)
        {
            return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
        }

        await LoadAsync(user);
        return Page();
    }

    public async Task<IActionResult> OnPostChangeEmailAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null)
        {
            return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(user);
            return Page();
        }

        var email = await _userManager.GetEmailAsync(user);
        if (!string.Equals(Input.NewEmail, email, StringComparison.OrdinalIgnoreCase))
        {
            var userId = await _userManager.GetUserIdAsync(user);
            var code = await _userManager.GenerateChangeEmailTokenAsync(user, Input.NewEmail);
            code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

            var callbackUrl = Url.Page(
                "/Account/ConfirmEmailChange",
                pageHandler: null,
                values: new { area = "Identity", userId, email = Input.NewEmail, code },
                protocol: Request.Scheme) ?? $"/Identity/Account/ConfirmEmailChange?userId={userId}&email={Uri.EscapeDataString(Input.NewEmail)}&code={code}";

            await _emailSender.SendEmailAsync(
                Input.NewEmail,
                "Confirm your ExamHub email address change",
                $"<p>You requested to change your ExamHub email address to <strong>{HtmlEncoder.Default.Encode(Input.NewEmail)}</strong>.</p>" +
                $"<p>Please confirm this change by clicking the link in your email:</p>" +
                $"<p><a href='{HtmlEncoder.Default.Encode(callbackUrl)}' style='display:inline-block;padding:10px 20px;background:#2563eb;color:#fff;text-decoration:none;border-radius:6px;font-weight:bold;'>Confirm Email Change</a></p>");

            StatusMessage = _emailService.LastDeliveryError == null
                ? $"Confirmation link to change email sent to {Input.NewEmail}. Please check your inbox."
                : $"Error sending email: {_emailService.LastDeliveryError}";
            return RedirectToPage();
        }

        StatusMessage = "Your email is unchanged.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSendVerificationEmailAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null)
        {
            return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
        }

        var userId = await _userManager.GetUserIdAsync(user);
        var email = await _userManager.GetEmailAsync(user) ?? string.Empty;
        var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

        var callbackUrl = Url.Page(
            "/Account/ConfirmEmail",
            pageHandler: null,
            values: new { area = "Identity", userId, code },
            protocol: Request.Scheme) ?? $"/Identity/Account/ConfirmEmail?userId={userId}&code={code}";

        await _emailSender.SendEmailAsync(
            email,
            "Verify your ExamHub email address",
            $"<p>Hello <strong>{HtmlEncoder.Default.Encode(email)}</strong>,</p>" +
            $"<p>Please confirm your ExamHub account email by clicking the button below:</p>" +
            $"<p><a href='{HtmlEncoder.Default.Encode(callbackUrl)}' style='display:inline-block;padding:10px 20px;background:#16a34a;color:#fff;text-decoration:none;border-radius:6px;font-weight:bold;'>Verify Email Address</a></p>");

        StatusMessage = _emailService.LastDeliveryError == null
            ? $"Verification email sent to {email}. Please check your inbox."
            : $"Error sending email: {_emailService.LastDeliveryError}";
        return RedirectToPage();
    }
}
