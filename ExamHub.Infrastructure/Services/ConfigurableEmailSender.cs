using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ExamHub.Infrastructure.Services;

public class SmtpRuntimeSettings
{
    public string SmtpHost { get; set; } = "smtp.gmail.com";
    public int SmtpPort { get; set; } = 587;
    public string SmtpUser { get; set; } = string.Empty;
    public string SmtpPass { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "ExamHub Platform";
    public bool EnableSsl { get; set; } = true;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(SmtpHost) &&
        !string.IsNullOrWhiteSpace(SmtpUser) &&
        !string.IsNullOrWhiteSpace(SmtpPass);
}

public interface IEmailOutboxService
{
    SmtpRuntimeSettings GetSmtpSettings();
    void UpdateSmtpSettings(SmtpRuntimeSettings settings);
    string? LastDeliveryError { get; }
    string? LastConfirmationUrl { get; }
    Task SendEmailAsync(string email, string subject, string htmlMessage);
}

public class ConfigurableEmailSender : IEmailOutboxService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<ConfigurableEmailSender> _logger;
    private SmtpRuntimeSettings? _manualOverride;

    public string? LastDeliveryError { get; private set; }
    public string? LastConfirmationUrl { get; private set; }

    public ConfigurableEmailSender(
        IConfiguration configuration,
        ILogger<ConfigurableEmailSender> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public SmtpRuntimeSettings GetSmtpSettings()
    {
        ReloadDotEnvFiles();

        if (_manualOverride is { IsConfigured: true })
        {
            return _manualOverride;
        }

        return new SmtpRuntimeSettings
        {
            SmtpHost = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_HOST"), _configuration["Email:SmtpHost"], "smtp.gmail.com"),
            SmtpPort = int.TryParse(FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_PORT"), _configuration["Email:SmtpPort"], "587"), out var p) ? p : 587,
            SmtpUser = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_USER"), _configuration["Email:SmtpUser"], ""),
            SmtpPass = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_PASS"), _configuration["Email:SmtpPass"], ""),
            FromAddress = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_FROM"), _configuration["Email:FromAddress"], ""),
            FromName = FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_FROM_NAME"), _configuration["Email:FromName"], "ExamHub Platform"),
            EnableSsl = !bool.TryParse(FirstNonEmpty(Environment.GetEnvironmentVariable("SMTP_ENABLE_SSL"), _configuration["Email:EnableSsl"], "true"), out var ssl) || ssl
        };
    }

    public void UpdateSmtpSettings(SmtpRuntimeSettings settings)
    {
        _manualOverride = settings;
        LastDeliveryError = null;

        Environment.SetEnvironmentVariable("SMTP_HOST", settings.SmtpHost);
        Environment.SetEnvironmentVariable("SMTP_PORT", settings.SmtpPort.ToString());
        Environment.SetEnvironmentVariable("SMTP_USER", settings.SmtpUser);
        Environment.SetEnvironmentVariable("SMTP_PASS", settings.SmtpPass);
        Environment.SetEnvironmentVariable("SMTP_FROM", settings.FromAddress);
        Environment.SetEnvironmentVariable("SMTP_FROM_NAME", settings.FromName);
    }

    public async Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        LastDeliveryError = null;
        var settings = GetSmtpSettings();

        var match = System.Text.RegularExpressions.Regex.Match(htmlMessage, @"href\s*=\s*['""]([^'""]+)['""]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (match.Success)
        {
            LastConfirmationUrl = WebUtility.HtmlDecode(match.Groups[1].Value);
        }

        if (!settings.IsConfigured)
        {
            LastDeliveryError = "SMTP_USER and SMTP_PASS are not set in your .env file yet.";
            _logger.LogWarning("Cannot deliver external email to {Email}: {Error}", email, LastDeliveryError);
            return;
        }

        var formattedHtml = WrapInEmailTemplate(subject, htmlMessage);
        var fromAddress = !string.IsNullOrWhiteSpace(settings.FromAddress) ? settings.FromAddress : settings.SmtpUser;

        try
        {
            using var client = new SmtpClient(settings.SmtpHost, settings.SmtpPort)
            {
                EnableSsl = settings.EnableSsl,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(settings.SmtpUser, settings.SmtpPass.Replace(" ", "")),
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 15000
            };

            using var mailMessage = new MailMessage
            {
                From = new MailAddress(fromAddress, settings.FromName),
                Subject = subject,
                Body = formattedHtml,
                IsBodyHtml = true
            };
            mailMessage.To.Add(email);

            await client.SendMailAsync(mailMessage);
            _logger.LogInformation("Real email successfully sent via SMTP ({Host}:{Port}) to {Email}", settings.SmtpHost, settings.SmtpPort, email);
        }
        catch (Exception ex)
        {
            LastDeliveryError = $"SMTP delivery failed ({settings.SmtpHost}:{settings.SmtpPort}): {ex.Message}";
            _logger.LogError(ex, "Failed to send email via SMTP to {Email}", email);
        }
    }

    public static void ReloadDotEnvFiles()
    {
        var currentDir = Directory.GetCurrentDirectory();
        var parentDir = Directory.GetParent(currentDir)?.FullName;

        string[] candidatePaths =
        [
            Path.Combine(currentDir, ".env"),
            parentDir != null ? Path.Combine(parentDir, ".env") : string.Empty
        ];

        foreach (var path in candidatePaths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                continue;

            foreach (var rawLine in File.ReadAllLines(path))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                    continue;

                var eqIdx = line.IndexOf('=');
                if (eqIdx <= 0)
                    continue;

                var key = line[..eqIdx].Trim();
                var value = line[(eqIdx + 1)..].Trim().Trim('"', '\'');

                if (!string.IsNullOrEmpty(value))
                {
                    Environment.SetEnvironmentVariable(key, value);
                }
            }
        }
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

    private static string WrapInEmailTemplate(string subject, string innerHtml)
    {
        return $"""
            <div style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; max-width: 600px; margin: 0 auto; border: 1px solid #e5e7eb; border-radius: 8px; overflow: hidden;">
                <div style="background: #1f2937; color: #ffffff; padding: 16px 24px;">
                    <h2 style="margin: 0; font-size: 18px;">ExamHub</h2>
                </div>
                <div style="padding: 24px; background: #ffffff; color: #111827; line-height: 1.6;">
                    <h3 style="margin-top: 0; color: #2563eb;">{WebUtility.HtmlEncode(subject)}</h3>
                    <div>{innerHtml}</div>
                </div>
                <div style="background: #f9fafb; padding: 12px 24px; font-size: 12px; color: #6b7280; border-top: 1px solid #e5e7eb;">
                    This is an automated message from ExamHub. Please do not reply directly to this email.
                </div>
            </div>
            """;
    }
}
