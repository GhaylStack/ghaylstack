using System.Net;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Modules.Identity.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class UserRegisteredEmailHandler(IMailService mailService, ILogger<UserRegisteredEmailHandler> logger)
    : IIntegrationEventHandler<UserRegisteredIntegrationEvent>
{
    private static readonly Action<ILogger, Exception?> ReportFailure = LoggerMessage.Define(
        LogLevel.Warning, new EventId(6109, "WelcomeEmailFailed"), "Welcome email delivery failed.");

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
            var mail = new MailRequest(
                [@event.Email], "Welcome!", body: $"<p>{WebUtility.HtmlEncode(greeting)}</p>", textBody: greeting);
            await mailService.SendAsync(mail, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Welcome delivery is best-effort, including cancellation. Transport errors may contain addresses.
            ReportFailure(logger, null);
        }
    }
}
