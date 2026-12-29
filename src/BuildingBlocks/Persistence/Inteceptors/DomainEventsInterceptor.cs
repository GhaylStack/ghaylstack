using GhaylStack.Framework.Core.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Framework.Persistence.Inteceptors;

public sealed partial class DomainEventsInterceptor(
    IPublisher publisher,
    ILogger<DomainEventsInterceptor> logger) : SaveChangesInterceptor
{
    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is not { } context)
        {
            return result;
        }

        var sources = context.ChangeTracker.Entries<IHasDomainEvents>()
            .Select(entry => entry.Entity)
            .Where(source => source.DomainEvents.Count > 0)
            .ToArray();
        if (sources.Length == 0)
        {
            return result;
        }

        cancellationToken.ThrowIfCancellationRequested();
        // A handler can save another entity in this context. Detach the entire batch
        // from the aggregates first so that nested saves see only their own events.
        var pending = sources.SelectMany(source => source.DomainEvents).ToArray();
        foreach (var source in sources)
        {
            source.ClearDomainEvents();
        }

        foreach (var notification in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await publisher.Publish(notification, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                LogHandlerFailure(logger, notification.GetType().Name, failure.GetType().Name);
            }
        }

        return result;
    }

    [LoggerMessage(Level = LogLevel.Error, Message =
        "A handler for {EventType} failed after persistence with {FailureType}.")]
    private static partial void LogHandlerFailure(ILogger logger, string eventType, string failureType);
}
