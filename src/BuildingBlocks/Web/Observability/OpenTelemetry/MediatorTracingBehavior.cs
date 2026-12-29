using System.Diagnostics;
using Mediator;

namespace GhaylStack.Framework.Web.Observability.OpenTelemetry;

/// <summary>Traces mediator dispatch without exporting message contents or exception text.</summary>
public sealed class MediatorTracingBehavior<TMessage, TResponse> : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    private readonly ActivitySource _activitySource;

    public MediatorTracingBehavior(ActivitySource activitySource)
    {
        ArgumentNullException.ThrowIfNull(activitySource);
        _activitySource = activitySource;
    }

    public ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(next);

        return _activitySource.HasListeners()
            ? TraceAsync(message, next, cancellationToken)
            : next(message, cancellationToken);
    }

    private async ValueTask<TResponse> TraceAsync(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestType = message.GetType();
        using var span = _activitySource.StartActivity($"Mediator {requestType.Name}", ActivityKind.Internal);
        span?.SetTag("mediator.request_type", requestType.FullName);

        try
        {
            var response = await next(message, cancellationToken).ConfigureAwait(false);
            span?.SetStatus(ActivityStatusCode.Ok);
            return response;
        }
        catch (Exception error)
        {
            span?.SetStatus(ActivityStatusCode.Error)
                .SetTag("exception.type", error.GetType().FullName)
                .SetTag("exception.message", "[REDACTED]");
            throw;
        }
    }
}
