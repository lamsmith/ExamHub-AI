using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.RateLimiting;
using ExamHub.Infrastructure.Persistence;
using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

ConfigurableEmailSender.ReloadDotEnvFiles();

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? string.Empty;
var useInMemory = builder.Environment.IsDevelopment() && (
    builder.Configuration.GetValue<bool>("Database:UseInMemory")
    || (!OperatingSystem.IsWindows() && connectionString.Contains("(localdb)", StringComparison.OrdinalIgnoreCase)));

builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    if (useInMemory)
    {
        options.UseInMemoryDatabase("ExamHubDb");
    }
    else
    {
        options.UseSqlServer(connectionString);
    }
});

builder.Services.AddDefaultIdentity<IdentityUser>(options =>
{
    options.SignIn.RequireConfirmedAccount = true;
    options.SignIn.RequireConfirmedEmail = true;
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireLowercase = true;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = true;
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<ApplicationDbContext>();

var googleClientId = ConfigurableEmailSender.ResolveSetting("GOOGLE_CLIENT_ID", builder.Configuration["Authentication:Google:ClientId"]);
var googleClientSecret = ConfigurableEmailSender.ResolveSetting("GOOGLE_CLIENT_SECRET", builder.Configuration["Authentication:Google:ClientSecret"]);
if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
{
    builder.Services.AddAuthentication().AddGoogle(options =>
    {
        options.ClientId = googleClientId;
        options.ClientSecret = googleClientSecret;
        options.Scope.Add("email");
        options.Scope.Add("profile");
        options.ClaimActions.MapJsonKey("email_verified", "verified_email");
        options.ClaimActions.MapJsonKey("email_verified", "email_verified");

        // Commit correlation cookie on path="/" with SameSite=Lax via a first-party 200 response
        // before navigating to Google, preventing Chrome/privacy extensions from dropping cookies
        // across a POST -> 302 -> accounts.google.com -> 302 -> /signin-google redirect chain.
        options.CorrelationCookie.Path = "/";
        options.CorrelationCookie.HttpOnly = true;
        options.CorrelationCookie.IsEssential = true;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;

        options.Events.OnRedirectToAuthorizationEndpoint = context =>
        {
            var targetUri = context.RedirectUri;
            var jsUrl = JsonSerializer.Serialize(targetUri);
            var htmlUrl = HtmlEncoder.Default.Encode(targetUri);

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
            return context.Response.WriteAsync(
                $"<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\" />" +
                $"<meta http-equiv=\"refresh\" content=\"0;url={htmlUrl}\" />" +
                $"<title>Redirecting to Google...</title></head><body>" +
                $"<p style=\"font-family:sans-serif;padding:2rem;\">Redirecting to Google Sign-In... " +
                $"<a href=\"{htmlUrl}\">Continue</a></p>" +
                $"<script>window.location.replace({jsUrl});</script></body></html>");
        };

        options.Events.OnRemoteFailure = context =>
        {
            var logger = context.HttpContext.RequestServices
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger("GoogleAuth");
            var cookieKeys = string.Join(", ", context.Request.Cookies.Keys);
            logger.LogWarning(
                context.Failure,
                "Google external authentication failed. Cookies present on callback: [{Cookies}]",
                cookieKeys);

            var message = Uri.EscapeDataString(context.Failure?.Message ?? "External authentication failed.");
            context.Response.Redirect($"/Identity/Account/ExternalLogin?handler=Callback&remoteError={message}");
            context.HandleResponse();
            return Task.CompletedTask;
        };
    });
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AuthLimiter", context =>
    {
        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 15,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

builder.Services.AddSingleton(new AiClientSettings
{
    AllowDevelopmentFallback = builder.Environment.IsDevelopment()
});
builder.Services.AddHttpClient<IChatClient, ConfigurableChatClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(45);
});

builder.Services.AddSingleton<ConfigurableEmailSender>();
builder.Services.AddSingleton<IEmailOutboxService>(sp => sp.GetRequiredService<ConfigurableEmailSender>());
builder.Services.AddSingleton<Microsoft.AspNetCore.Identity.UI.Services.IEmailSender, IdentityEmailSenderAdapter>();

builder.Services.AddScoped<IPdfExtractorService, PdfExtractorService>();
builder.Services.AddScoped<IAiQuestionGeneratorService, AiQuestionGeneratorService>();
builder.Services.AddScoped<IExamEvaluationService, ExamEvaluationService>();
builder.Services.AddScoped<ISpacedRepetitionService, SpacedRepetitionService>();

builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages();

var app = builder.Build();

await DbInitializer.SeedAsync(app.Services, seedDevelopmentDemoData: app.Environment.IsDevelopment());

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseSession();

app.MapRazorPages();

app.MapControllerRoute(
    name: "areas",
    pattern: "{area=Student}/{controller=Home}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
