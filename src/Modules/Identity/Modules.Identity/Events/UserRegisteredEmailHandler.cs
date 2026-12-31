using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Modules.Identity.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class UserRegisteredEmailHandler : IIntegrationEventHandler<UserRegisteredIntegrationEvent>
{
    private static readonly Action<ILogger, Exception?> ReportFailure = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(6109, "WelcomeEmailFailed"),
        "Welcome email delivery failed.");

    private readonly IMailService _mailService;
    private readonly ILogger<UserRegisteredEmailHandler> _logger;

    public UserRegisteredEmailHandler(IMailService mailService, ILogger<UserRegisteredEmailHandler> logger)
    {
        _mailService = mailService;
        _logger = logger;
    }

    public async Task HandleAsync(UserRegisteredIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        if (string.IsNullOrWhiteSpace(@event.Email))
        {
            return;
        }

        try
        {
            var greeting = $"Hi {@event.FirstName}, thanks for registering.";
            var request = new MailRequest(
                to: [@event.Email],
                subject: "Welcome!",
                body: $"<p>{WebUtility.HtmlEncode(greeting)}</p>",
                bcc: [],
                cc: [],
                attachmentData: new Dictionary<string, byte[]>(),
                headers: new Dictionary<string, string>(),
                textBody: greeting);

            await _mailService.SendAsync(request, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Delivery is best effort even on cancellation. Transport errors can expose recipient data.
            ReportFailure(_logger, null);
        }
    }
}
