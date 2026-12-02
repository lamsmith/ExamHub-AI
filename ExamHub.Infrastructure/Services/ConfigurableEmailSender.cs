using System.Collections.Concurrent;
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

public record EmailDeliveryResult(bool Succeeded, string? ErrorMessage = null);

public interface IEmailOutboxService
{
    SmtpRuntimeSettings GetSmtpSettings();
    Task<EmailDeliveryResult> SendEmailWithResultAsync(string email, string subject, string htmlMessage, CancellationToken ct = default);
    Task SendEmailAsync(string email, string subject, string htmlMessage);
}

public class ConfigurableEmailSender : IEmailOutboxService
{
    private static readonly object DotEnvLock = new();
    private static readonly ConcurrentDictionary<string, string> DotEnvValues = new(StringComparer.OrdinalIgnoreCase);

    private readonly IConfiguration _configuration;
    private readonly ILogger<ConfigurableEmailSender> _logger;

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

        return new SmtpRuntimeSettings
        {
            SmtpHost = ResolveSetting("SMTP_HOST", _configuration["Email:SmtpHost"], "smtp.gmail.com"),
            SmtpPort = int.TryParse(ResolveSetting("SMTP_PORT", _configuration["Email:SmtpPort"], "587"), out var p) ? p : 587,
            SmtpUser = ResolveSetting("SMTP_USER", _configuration["Email:SmtpUser"], ""),
            SmtpPass = ResolveSetting("SMTP_PASS", _configuration["Email:SmtpPass"], ""),
            FromAddress = ResolveSetting("SMTP_FROM", _configuration["Email:FromAddress"], ""),
            FromName = ResolveSetting("SMTP_FROM_NAME", _configuration["Email:FromName"], "ExamHub Platform"),
            EnableSsl = !bool.TryParse(ResolveSetting("SMTP_ENABLE_SSL", _configuration["Email:EnableSsl"], "true"), out var ssl) || ssl
        };
    }

    public async Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        await SendEmailWithResultAsync(email, subject, htmlMessage);
    }

    public async Task<EmailDeliveryResult> SendEmailWithResultAsync(string email, string subject, string htmlMessage, CancellationToken ct = default)
    {
        var settings = GetSmtpSettings();

        if (!settings.IsConfigured)
        {
            const string msg = "SMTP credentials (SMTP_USER and SMTP_PASS) are not configured in .env or environment variables.";
            _logger.LogWarning("Cannot deliver external email to {Email}: {Error}", email, msg);
            return new EmailDeliveryResult(false, msg);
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
                Timeout = 8000
            };

            using var mailMessage = new MailMessage
            {
                From = new MailAddress(fromAddress, settings.FromName),
                Subject = subject,
                Body = formattedHtml,
                IsBodyHtml = true
            };
            mailMessage.To.Add(email);

            await client.SendMailAsync(mailMessage, ct);
            _logger.LogInformation("Email successfully delivered via SMTP ({Host}:{Port}) to {Email}", settings.SmtpHost, settings.SmtpPort, email);
            return new EmailDeliveryResult(true);
        }
        catch (Exception ex)
        {
            var error = $"SMTP delivery failed ({settings.SmtpHost}:{settings.SmtpPort}): {ex.Message}";
            _logger.LogError(ex, "Failed to send email via SMTP to {Email}", email);
            return new EmailDeliveryResult(false, error);
        }
    }

    /// <summary>
    /// Resolves a setting with strict precedence:
    /// 1. Real OS environment variable (never overwritten by .env)
    /// 2. Local .env file (which overrides parent .env)
    /// 3. appsettings.json configuration
    /// 4. Fallback default value
    /// </summary>
    public static string ResolveSetting(string envKey, string? configValue = null, string defaultValue = "")
    {
        var osValue = Environment.GetEnvironmentVariable(envKey);
        if (!string.IsNullOrWhiteSpace(osValue))
        {
            return osValue;
        }

        if (DotEnvValues.TryGetValue(envKey, out var dotEnvVal) && !string.IsNullOrWhiteSpace(dotEnvVal))
        {
            return dotEnvVal;
        }

        if (!string.IsNullOrWhiteSpace(configValue))
        {
            return configValue;
        }

        return defaultValue;
    }

    public static void ReloadDotEnvFiles()
    {
        lock (DotEnvLock)
        {
            DotEnvValues.Clear();

            var currentDir = Directory.GetCurrentDirectory();
            var parentDir = Directory.GetParent(currentDir)?.FullName;

            // Load parent .env first, then local .env so local .env takes precedence over parent .env
            string[] candidatePaths =
            [
                parentDir != null ? Path.Combine(parentDir, ".env") : string.Empty,
                Path.Combine(currentDir, ".env")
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
                        DotEnvValues[key] = value;
                    }
                }
            }
        }
    }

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
