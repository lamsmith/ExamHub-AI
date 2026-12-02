using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Encodings.Web;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace ExamHub.Web.Areas.Identity.Pages.Account.Manage;

[Authorize]
public class EmailModel : PageModel
{
    private readonly UserManager<IdentityUser> _userManager;
    private readonly IEmailOutboxService _emailService;
    private readonly IConfiguration _configuration;

    public EmailModel(
        UserManager<IdentityUser> userManager,
        IEmailOutboxService emailService,
        IConfiguration configuration)
    {
        _userManager = userManager;
        _emailService = emailService;
        _configuration = configuration;
    }

    public string Email { get; set; } = string.Empty;
    public bool IsEmailConfirmed { get; set; }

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

            var callbackUrl = BuildSafeCallbackUrl("/Account/ConfirmEmailChange", new { area = "Identity", userId, email = Input.NewEmail, code });

            var delivery = await _emailService.SendEmailWithResultAsync(
                Input.NewEmail,
                "Confirm your ExamHub email address change",
                $"<p>You requested to change your ExamHub email address to <strong>{HtmlEncoder.Default.Encode(Input.NewEmail)}</strong>.</p>" +
                $"<p>Please confirm this change by clicking the link in your email:</p>" +
                $"<p><a href='{HtmlEncoder.Default.Encode(callbackUrl)}' style='display:inline-block;padding:10px 20px;background:#2563eb;color:#fff;text-decoration:none;border-radius:6px;font-weight:bold;'>Confirm Email Change</a></p>",
                HttpContext.RequestAborted);

            StatusMessage = delivery.Succeeded
                ? $"Confirmation link to change email sent to {Input.NewEmail}. Please check your inbox."
                : "Error: Unable to deliver confirmation email right now. Please contact an administrator.";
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

        var callbackUrl = BuildSafeCallbackUrl("/Account/ConfirmEmail", new { area = "Identity", userId, code });

        var delivery = await _emailService.SendEmailWithResultAsync(
            email,
            "Verify your ExamHub email address",
            $"<p>Hello <strong>{HtmlEncoder.Default.Encode(email)}</strong>,</p>" +
            $"<p>Please confirm your ExamHub account email by clicking the button below:</p>" +
            $"<p><a href='{HtmlEncoder.Default.Encode(callbackUrl)}' style='display:inline-block;padding:10px 20px;background:#16a34a;color:#fff;text-decoration:none;border-radius:6px;font-weight:bold;'>Verify Email Address</a></p>",
            HttpContext.RequestAborted);

        StatusMessage = delivery.Succeeded
            ? $"Verification email sent to {email}. Please check your inbox."
            : "Error: Unable to deliver verification email right now. Please contact an administrator.";
        return RedirectToPage();
    }

    private string BuildSafeCallbackUrl(string pageName, object routeValues)
    {
        var relativePath = Url.Page(pageName, pageHandler: null, values: routeValues) ?? "/";
        var publicBaseUrl = ConfigurableEmailSender.ResolveSetting("APP_PUBLIC_BASE_URL", _configuration["App:PublicBaseUrl"]);
        if (!string.IsNullOrWhiteSpace(publicBaseUrl))
        {
            return $"{publicBaseUrl.TrimEnd('/')}{relativePath}";
        }

        return Url.Page(pageName, pageHandler: null, values: routeValues, protocol: Request.Scheme) ?? relativePath;
    }
}
