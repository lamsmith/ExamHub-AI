using System.Security.Claims;
using ExamHub.Infrastructure.Persistence;
using ExamHub.Web.Areas.Identity.Pages.Account;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ExamHub.Tests;

public class ExternalLoginTests
{
    private sealed class FakeSignInManager : SignInManager<IdentityUser>
    {
        public ExternalLoginInfo? ExternalLoginInfoToReturn { get; set; }
        public Microsoft.AspNetCore.Identity.SignInResult ExternalLoginSignInResult { get; set; } =
            Microsoft.AspNetCore.Identity.SignInResult.Failed;
        public List<AuthenticationScheme> ConfiguredSchemes { get; set; } = new();
        public IdentityUser? LastSignedInUser { get; private set; }

        public FakeSignInManager(UserManager<IdentityUser> userManager)
            : base(
                userManager,
                new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
                new FakeUserClaimsPrincipalFactory(userManager),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                NullLogger<SignInManager<IdentityUser>>.Instance,
                new FakeAuthenticationSchemeProvider(),
                new DefaultUserConfirmation<IdentityUser>())
        {
        }

        public override Task<IEnumerable<AuthenticationScheme>> GetExternalAuthenticationSchemesAsync() =>
            Task.FromResult<IEnumerable<AuthenticationScheme>>(ConfiguredSchemes);

        public override Task<ExternalLoginInfo?> GetExternalLoginInfoAsync(string? expectedXsrf = null) =>
            Task.FromResult(ExternalLoginInfoToReturn);

        public override Task<Microsoft.AspNetCore.Identity.SignInResult> ExternalLoginSignInAsync(
            string loginProvider, string providerKey, bool isPersistent, bool bypassTwoFactor) =>
            Task.FromResult(ExternalLoginSignInResult);

        public override Task SignInAsync(IdentityUser user, bool isPersistent, string? authenticationMethod = null)
        {
            LastSignedInUser = user;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeUserClaimsPrincipalFactory : IUserClaimsPrincipalFactory<IdentityUser>
    {
        private readonly UserManager<IdentityUser> _userManager;
        public FakeUserClaimsPrincipalFactory(UserManager<IdentityUser> userManager) => _userManager = userManager;
        public Task<ClaimsPrincipal> CreateAsync(IdentityUser user) =>
            Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, user.UserName ?? "") }, "Test")));
    }

    private sealed class FakeAuthenticationSchemeProvider : AuthenticationSchemeProvider
    {
        public FakeAuthenticationSchemeProvider() : base(Options.Create(new AuthenticationOptions())) { }
    }

    private sealed class SimpleUrlHelper : IUrlHelper
    {
        public SimpleUrlHelper(ActionContext actionContext) => ActionContext = actionContext;
        public ActionContext ActionContext { get; }
        public string? Action(UrlActionContext actionContext) => "/";
        public string Content(string? contentPath) => string.IsNullOrEmpty(contentPath) ? "/" : contentPath.TrimStart('~');
        public bool IsLocalUrl(string? url) => !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//");
        public string? Link(string? routeName, object? values) => "/";
        public string? RouteUrl(UrlRouteContext routeContext) => "/";
    }

    private sealed class TestTempDataProvider : ITempDataProvider
    {
        private readonly Dictionary<string, object?> _data = new();
        public IDictionary<string, object?> LoadTempData(HttpContext context) => _data;
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values)
        {
            _data.Clear();
            foreach (var kv in values) _data[kv.Key] = kv.Value;
        }
    }

    private static (
        ApplicationDbContext Db,
        UserManager<IdentityUser> UserManager,
        RoleManager<IdentityRole> RoleManager,
        FakeSignInManager SignInManager,
        ExternalLoginModel Page) CreateHarness()
    {
        var dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new ApplicationDbContext(dbOptions);

        var userStore = new UserStore<IdentityUser>(db);
        var identityOptions = Options.Create(new IdentityOptions
        {
            SignIn = { RequireConfirmedEmail = true },
            Lockout = { AllowedForNewUsers = true }
        });

        var userManager = new UserManager<IdentityUser>(
            userStore,
            identityOptions,
            new PasswordHasher<IdentityUser>(),
            new[] { new UserValidator<IdentityUser>() },
            Array.Empty<IPasswordValidator<IdentityUser>>(),
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            services: null!,
            NullLogger<UserManager<IdentityUser>>.Instance);

        var roleStore = new RoleStore<IdentityRole>(db);
        var roleManager = new RoleManager<IdentityRole>(
            roleStore,
            new[] { new RoleValidator<IdentityRole>() },
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            NullLogger<RoleManager<IdentityRole>>.Instance);

        var signInManager = new FakeSignInManager(userManager);

        var httpContext = new DefaultHttpContext();
        var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());
        var page = new ExternalLoginModel(
            signInManager,
            userManager,
            roleManager,
            userStore,
            NullLogger<ExternalLoginModel>.Instance)
        {
            PageContext = new PageContext(actionContext),
            Url = new SimpleUrlHelper(actionContext),
            TempData = new TempDataDictionary(httpContext, new TestTempDataProvider())
        };

        return (db, userManager, roleManager, signInManager, page);
    }

    private static ExternalLoginInfo CreateGoogleInfo(string email, string providerKey, bool emailVerified)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, providerKey),
            new(ClaimTypes.Email, email),
            new("email_verified", emailVerified ? "true" : "false")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Google"));
        return new ExternalLoginInfo(principal, "Google", providerKey, "Google");
    }

    [Fact]
    public async Task OnGetCallbackAsync_NewVerifiedGoogleUser_CreatesConfirmedStudentAndLinksLogin()
    {
        var (db, userManager, _, signInManager, page) = CreateHarness();
        await using var _ = db;

        signInManager.ExternalLoginInfoToReturn = CreateGoogleInfo("new.student@gmail.com", "google-sub-1", emailVerified: true);

        var result = await page.OnGetCallbackAsync("/Student/Exam");

        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal("/Student/Exam", redirect.Url);

        var createdUser = await userManager.FindByEmailAsync("new.student@gmail.com");
        Assert.NotNull(createdUser);
        Assert.True(createdUser.EmailConfirmed);
        Assert.True(await userManager.IsInRoleAsync(createdUser, "Student"));
        Assert.False(await userManager.IsInRoleAsync(createdUser, "Tutor"));
        Assert.False(await userManager.IsInRoleAsync(createdUser, "Admin"));

        var logins = await userManager.GetLoginsAsync(createdUser);
        var googleLogin = Assert.Single(logins);
        Assert.Equal("Google", googleLogin.LoginProvider);
        Assert.Equal("google-sub-1", googleLogin.ProviderKey);
        Assert.Equal(createdUser.Id, signInManager.LastSignedInUser?.Id);
    }

    [Fact]
    public async Task OnGetCallbackAsync_UnverifiedGoogleEmail_RejectsWithoutCreatingUser()
    {
        var (db, userManager, _, signInManager, page) = CreateHarness();
        await using var _ = db;

        signInManager.ExternalLoginInfoToReturn = CreateGoogleInfo("unverified@gmail.com", "google-sub-2", emailVerified: false);

        var result = await page.OnGetCallbackAsync("/Student/Exam");

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("./Login", redirect.PageName);
        Assert.Contains("verify your email", page.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Null(await userManager.FindByEmailAsync("unverified@gmail.com"));
        Assert.Null(signInManager.LastSignedInUser);
    }

    [Fact]
    public async Task OnGetCallbackAsync_ExistingConfirmedTutor_LinksGoogleAndAvoidsStudentBounce()
    {
        var (db, userManager, roleManager, signInManager, page) = CreateHarness();
        await using var _ = db;

        await roleManager.CreateAsync(new IdentityRole("Tutor"));
        var tutor = new IdentityUser { UserName = "tutor@gmail.com", Email = "tutor@gmail.com", EmailConfirmed = true };
        Assert.True((await userManager.CreateAsync(tutor)).Succeeded);
        await userManager.AddToRoleAsync(tutor, "Tutor");

        signInManager.ExternalLoginInfoToReturn = CreateGoogleInfo("tutor@gmail.com", "google-sub-3", emailVerified: true);

        var result = await page.OnGetCallbackAsync("/Student/Exam");

        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal("~/", redirect.Url); // Non-Student avoids /Student AccessDenied bounce

        var logins = await userManager.GetLoginsAsync(tutor);
        Assert.Single(logins, l => l.LoginProvider == "Google" && l.ProviderKey == "google-sub-3");
        Assert.Equal(tutor.Id, signInManager.LastSignedInUser?.Id);
    }

    [Fact]
    public async Task OnGetCallbackAsync_ExistingUnconfirmedUser_BlocksAutoLinking()
    {
        var (db, userManager, _, signInManager, page) = CreateHarness();
        await using var _ = db;

        var existing = new IdentityUser { UserName = "pending@gmail.com", Email = "pending@gmail.com", EmailConfirmed = false };
        Assert.True((await userManager.CreateAsync(existing)).Succeeded);

        signInManager.ExternalLoginInfoToReturn = CreateGoogleInfo("pending@gmail.com", "google-sub-4", emailVerified: true);

        var result = await page.OnGetCallbackAsync("/Student/Exam");

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("./Login", redirect.PageName);
        Assert.Contains("unverified account", page.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await userManager.GetLoginsAsync(existing));
        Assert.Null(signInManager.LastSignedInUser);
    }

    [Fact]
    public async Task OnPostAsync_UnconfiguredProvider_RedirectsToLoginWithError()
    {
        var (db, _, _, _, page) = CreateHarness();
        await using var _ = db;

        var result = await page.OnPostAsync("Google", "/Student/Exam");

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("./Login", redirect.PageName);
        Assert.Contains("not configured", page.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }
}
