using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ExamHub.Web.Areas.Identity.Pages.Account;

[AllowAnonymous]
[EnableRateLimiting("AuthLimiter")]
public class ExternalLoginModel : PageModel
{
    private readonly SignInManager<IdentityUser> _signInManager;
    private readonly UserManager<IdentityUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly IUserStore<IdentityUser> _userStore;
    private readonly IUserEmailStore<IdentityUser> _emailStore;
    private readonly ILogger<ExternalLoginModel> _logger;

    public ExternalLoginModel(
        SignInManager<IdentityUser> signInManager,
        UserManager<IdentityUser> userManager,
        RoleManager<IdentityRole> roleManager,
        IUserStore<IdentityUser> userStore,
        ILogger<ExternalLoginModel> logger)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _roleManager = roleManager;
        _userStore = userStore;
        _emailStore = (IUserEmailStore<IdentityUser>)_userStore;
        _logger = logger;
    }

    public string? ProviderDisplayName { get; set; }

    public string? ReturnUrl { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public IActionResult OnGet() => RedirectToPage("./Login");

    public async Task<IActionResult> OnPostAsync(string provider, string? returnUrl = null)
    {
        returnUrl = SanitizeReturnUrl(returnUrl);

        var schemes = await _signInManager.GetExternalAuthenticationSchemesAsync();
        if (string.IsNullOrWhiteSpace(provider) ||
            !schemes.Any(s => string.Equals(s.Name, provider, StringComparison.OrdinalIgnoreCase)))
        {
            ErrorMessage = "The selected external login provider is not configured.";
            return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
        }

        var redirectUrl = Url.Page("./ExternalLogin", pageHandler: "Callback", values: new { returnUrl });
        var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
        return new ChallengeResult(provider, properties);
    }

    public async Task<IActionResult> OnGetCallbackAsync(string? returnUrl = null, string? remoteError = null)
    {
        returnUrl = SanitizeReturnUrl(returnUrl);

        if (!string.IsNullOrEmpty(remoteError))
        {
            ErrorMessage = $"External sign-in failed: {remoteError}";
            return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
        }

        var info = await _signInManager.GetExternalLoginInfoAsync();
        if (info == null)
        {
            ErrorMessage = "Could not load external login information. Please try again.";
            return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
        }

        ProviderDisplayName = info.ProviderDisplayName;
        ReturnUrl = returnUrl;

        // 1. Existing user already linked to this external login
        var signInResult = await _signInManager.ExternalLoginSignInAsync(
            info.LoginProvider,
            info.ProviderKey,
            isPersistent: false,
            bypassTwoFactor: false);

        if (signInResult.Succeeded)
        {
            _logger.LogInformation("User logged in with {LoginProvider} provider.", info.LoginProvider);
            var linkedUser = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
            return await RedirectAfterSignInAsync(linkedUser, returnUrl);
        }

        if (signInResult.RequiresTwoFactor)
        {
            return RedirectToPage("./LoginWith2fa", new { ReturnUrl = returnUrl, RememberMe = false });
        }

        if (signInResult.IsLockedOut)
        {
            ErrorMessage = "This account has been temporarily locked. Please try again in 15 minutes.";
            return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
        }

        if (signInResult.IsNotAllowed)
        {
            ErrorMessage = "You must verify your email address before signing in.";
            return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
        }

        // 2. First-time external login: inspect verified email claim
        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrWhiteSpace(email))
        {
            ErrorMessage = $"Your {info.ProviderDisplayName ?? info.LoginProvider} account did not share an email address.";
            return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
        }

        var emailVerifiedClaim = info.Principal.FindFirstValue("email_verified");
        var isEmailVerified = string.Equals(emailVerifiedClaim, "true", StringComparison.OrdinalIgnoreCase);

        if (!isEmailVerified)
        {
            ErrorMessage = $"Please verify your email address with {info.ProviderDisplayName ?? info.LoginProvider} before signing in.";
            return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
        }

        // 3. Check if an account already exists with this email
        var existingUser = await _userManager.FindByEmailAsync(email);
        if (existingUser != null)
        {
            if (await _userManager.IsLockedOutAsync(existingUser))
            {
                ErrorMessage = "This account has been temporarily locked. Please try again in 15 minutes.";
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }

            if (!existingUser.EmailConfirmed)
            {
                ErrorMessage = "An unverified account with this email already exists. Please verify your email or sign in with your password first.";
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }

            var addLoginResult = await _userManager.AddLoginAsync(existingUser, info);
            if (!addLoginResult.Succeeded)
            {
                foreach (var error in addLoginResult.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
                return Page();
            }

            await _signInManager.SignInAsync(existingUser, isPersistent: false, info.LoginProvider);
            _logger.LogInformation("Linked {LoginProvider} login to existing account {Email}.", info.LoginProvider, email);
            return await RedirectAfterSignInAsync(existingUser, returnUrl);
        }

        // 4. Create new least-privilege Student account
        var newUser = new IdentityUser
        {
            EmailConfirmed = true
        };
        await _userStore.SetUserNameAsync(newUser, email, CancellationToken.None);
        await _emailStore.SetEmailAsync(newUser, email, CancellationToken.None);

        var createResult = await _userManager.CreateAsync(newUser);
        if (!createResult.Succeeded)
        {
            foreach (var error in createResult.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return Page();
        }

        const string defaultRole = "Student";
        if (!await _roleManager.RoleExistsAsync(defaultRole))
        {
            await _roleManager.CreateAsync(new IdentityRole(defaultRole));
        }
        await _userManager.AddToRoleAsync(newUser, defaultRole);

        var linkResult = await _userManager.AddLoginAsync(newUser, info);
        if (!linkResult.Succeeded)
        {
            foreach (var error in linkResult.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return Page();
        }

        await _signInManager.SignInAsync(newUser, isPersistent: false, info.LoginProvider);
        _logger.LogInformation("Created new Student account via {LoginProvider} for {Email}.", info.LoginProvider, email);
        return await RedirectAfterSignInAsync(newUser, returnUrl);
    }

    private string SanitizeReturnUrl(string? returnUrl)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return returnUrl;
        }
        return Url.Content("~/");
    }

    private async Task<IActionResult> RedirectAfterSignInAsync(IdentityUser? user, string returnUrl)
    {
        if (user != null)
        {
            var isStudent = await _userManager.IsInRoleAsync(user, "Student");
            if (!isStudent && returnUrl.StartsWith("/Student", StringComparison.OrdinalIgnoreCase))
            {
                return LocalRedirect("~/");
            }
        }
        return LocalRedirect(returnUrl);
    }
}
