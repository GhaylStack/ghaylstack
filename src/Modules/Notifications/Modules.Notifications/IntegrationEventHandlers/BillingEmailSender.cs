using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Notifications.IntegrationEventHandlers;

internal static class BillingEmailSender
{
    private static readonly Action<ILogger, string, string, Exception?> LogFailure =
        LoggerMessage.Define<string, string>(LogLevel.Warning, default,
            "Billing email delivery failed for {Context} ({FailureType}).");

    public static async Task SendAsync(
        IMailService mail,
        ILogger logger,
        string? email,
        string subject,
        string body,
        string textBody,
        string context,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        try
        {
            var request = new MailRequest([email], subject, body, textBody: textBody);
            await mail.SendAsync(request, ct).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            // Transport exceptions can quote the recipient or the body. Keep both out of diagnostics.
            LogFailure(logger, context, failure.GetType().Name, null);
        }
    }
}
