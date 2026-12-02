using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Encodings.Web;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace ExamHub.Web.Areas.Identity.Pages.Account;

[EnableRateLimiting("AuthLimiter")]
public class RegisterModel : PageModel
{
    private readonly SignInManager<IdentityUser> _signInManager;
    private readonly UserManager<IdentityUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly IUserStore<IdentityUser> _userStore;
    private readonly IUserEmailStore<IdentityUser> _emailStore;
    private readonly ILogger<RegisterModel> _logger;
    private readonly IEmailOutboxService _emailService;
    private readonly IWebHostEnvironment _hostEnv;
    private readonly IConfiguration _configuration;

    public RegisterModel(
        UserManager<IdentityUser> userManager,
        RoleManager<IdentityRole> roleManager,
        IUserStore<IdentityUser> userStore,
        SignInManager<IdentityUser> signInManager,
        ILogger<RegisterModel> logger,
        IEmailOutboxService emailService,
        IWebHostEnvironment hostEnv,
        IConfiguration configuration)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _userStore = userStore;
        _emailStore = (IUserEmailStore<IdentityUser>)_userStore;
        _signInManager = signInManager;
        _logger = logger;
        _emailService = emailService;
        _hostEnv = hostEnv;
        _configuration = configuration;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? ReturnUrl { get; set; }

    public IList<AuthenticationScheme> ExternalLogins { get; set; } = new List<AuthenticationScheme>();

    public class InputModel
    {
        [Required]
        [EmailAddress]
        [Display(Name = "Email Address")]
        public string Email { get; set; } = string.Empty;

        [Required]
        [StringLength(100, ErrorMessage = "The {0} must be at least {2} and at max {1} characters long.", MinimumLength = 8)]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Display(Name = "Confirm Password")]
        [Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public async Task OnGetAsync(string? returnUrl = null)
    {
        ReturnUrl = returnUrl;
        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        returnUrl ??= Url.Content("~/");
        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var user = new IdentityUser();
        await _userStore.SetUserNameAsync(user, Input.Email, CancellationToken.None);
        await _emailStore.SetEmailAsync(user, Input.Email, CancellationToken.None);

        var result = await _userManager.CreateAsync(user, Input.Password);

        if (result.Succeeded)
        {
            _logger.LogInformation("New Student account created for {Email}.", Input.Email);

            const string defaultRole = "Student";
            if (!await _roleManager.RoleExistsAsync(defaultRole))
            {
                await _roleManager.CreateAsync(new IdentityRole(defaultRole));
            }
            await _userManager.AddToRoleAsync(user, defaultRole);

            var userId = await _userManager.GetUserIdAsync(user);
            var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
            code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

            var callbackUrl = BuildSafeCallbackUrl("/Account/ConfirmEmail", new { area = "Identity", userId, code, returnUrl });

            var smtpConfigured = _emailService.GetSmtpSettings().IsConfigured;
            if (smtpConfigured)
            {
                var delivery = await _emailService.SendEmailWithResultAsync(
                    Input.Email,
                    "Confirm your ExamHub email address",
                    $"<p>Welcome to <strong>ExamHub</strong>!</p>" +
                    $"<p>Please verify your email address by clicking the button below:</p>" +
                    $"<p><a href='{HtmlEncoder.Default.Encode(callbackUrl)}' style='display:inline-block;padding:10px 20px;background:#2563eb;color:#fff;text-decoration:none;border-radius:6px;font-weight:bold;'>Verify My Email Address</a></p>",
                    HttpContext.RequestAborted);

                if (!delivery.Succeeded)
                {
                    TempData["EmailDeliveryWarning"] = "We could not deliver the verification email right now. Please contact an administrator or retry shortly.";
                }
            }
            else if (_hostEnv.IsDevelopment())
            {
                // Development-only, cookie-bound TempData (never shared across users in a singleton)
                _logger.LogInformation("[DEV ONLY] SMTP not configured. Verification link for {Email}: {CallbackUrl}", Input.Email, callbackUrl);
                TempData["DevConfirmUrl"] = callbackUrl;
            }
            else
            {
                _logger.LogError("Registration email could not be sent in {Env}: SMTP is not configured.", _hostEnv.EnvironmentName);
                TempData["EmailDeliveryWarning"] = "Email delivery is not configured on this server. Please contact an administrator.";
            }

            return RedirectToPage("RegisterConfirmation", new { email = Input.Email });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Description);
        }

        return Page();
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
