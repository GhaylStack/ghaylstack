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

public sealed class UserRegisteredEmailHandler(
    IMailService mailService,
    ILogger<UserRegisteredEmailHandler> logger)
    : IIntegrationEventHandler<UserRegisteredIntegrationEvent>
{
    private static readonly Action<ILogger, Exception?> ReportFailure = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(6109, "WelcomeEmailFailed"),
        "Welcome email delivery failed.");

    public async Task HandleAsync(UserRegisteredIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        var recipient = @event.Email;
        if (string.IsNullOrWhiteSpace(recipient))
        {
            return;
        }

        try
        {
            var welcome = PrepareWelcome(recipient, @event.FirstName);
            await mailService.SendAsync(welcome, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Delivery is best effort even on cancellation. Transport errors can expose recipient data.
            ReportFailure(logger, null);
        }
    }

    private static MailRequest PrepareWelcome(string recipient, string? firstName)
    {
        var text = $"Hi {firstName}, thanks for registering.";
        var html = $"<p>{WebUtility.HtmlEncode(text)}</p>";

        return new MailRequest(
            to: [recipient],
            subject: "Welcome!",
            body: html,
            bcc: [],
            cc: [],
            attachmentData: new Dictionary<string, byte[]>(),
            headers: new Dictionary<string, string>(),
            textBody: text);
    }
}
