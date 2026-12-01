using ExamHub.Infrastructure.Services;
using Microsoft.AspNetCore.Identity.UI.Services;

namespace ExamHub.Infrastructure.Services;

public class IdentityEmailSenderAdapter : IEmailSender
{
    private readonly IEmailOutboxService _emailOutboxService;

    public IdentityEmailSenderAdapter(IEmailOutboxService emailOutboxService)
    {
        _emailOutboxService = emailOutboxService;
    }

    public Task SendEmailAsync(string email, string subject, string htmlMessage) =>
        _emailOutboxService.SendEmailAsync(email, subject, htmlMessage);
}
