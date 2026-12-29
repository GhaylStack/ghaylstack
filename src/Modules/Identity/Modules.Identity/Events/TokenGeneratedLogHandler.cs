using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Identity.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class TokenGeneratedLogHandler(ILogger<TokenGeneratedLogHandler> logger)
    : IIntegrationEventHandler<TokenGeneratedIntegrationEvent>
{
    private static readonly Action<ILogger, DateTime, bool, Exception?> Report = LoggerMessage.Define<DateTime, bool>(
        LogLevel.Information, new EventId(6108, "TokenGenerated"),
        "Access token issued. UTC expiry {ExpiresAtUtc}. Fingerprint recorded {HasFingerprint}.");

    public Task HandleAsync(TokenGeneratedIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ct.ThrowIfCancellationRequested();
        if (logger.IsEnabled(LogLevel.Information))
        {
            Report(logger, @event.AccessTokenExpiresAtUtc, !string.IsNullOrWhiteSpace(@event.TokenFingerprint), null);
        }

        return Task.CompletedTask;
    }
}
