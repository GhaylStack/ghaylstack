using System.Collections.Concurrent;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Inbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Framework.Eventing.InMemory;

public sealed partial class InMemoryEventBus(
    IServiceProvider serviceProvider,
    ILogger<InMemoryEventBus> logger,
    IEventTenantScope tenantScope) : IEventBus
{
    private static readonly ConcurrentDictionary<Type, IDispatch> Routes = new();

    public async Task PublishAsync(IEnumerable<IIntegrationEvent> events, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        ct.ThrowIfCancellationRequested();
        foreach (var item in events)
        {
            await PublishAsync(item, ct).ConfigureAwait(false);
        }
    }

    public Task PublishAsync(IIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ct.ThrowIfCancellationRequested();
        var route = Routes.GetOrAdd(@event.GetType(), static eventType =>
            (IDispatch)Activator.CreateInstance(typeof(Dispatch<>).MakeGenericType(eventType))!);
        return tenantScope.ExecuteAsync(@event.TenantId,
            token => route.RunAsync(serviceProvider, logger, @event, token), ct);
    }

    private interface IDispatch
    {
        Task RunAsync(IServiceProvider root, ILogger logger, IIntegrationEvent value, CancellationToken ct);
    }

    private sealed class Dispatch<TEvent> : IDispatch where TEvent : IIntegrationEvent
    {
        public async Task RunAsync(IServiceProvider root, ILogger logger, IIntegrationEvent value, CancellationToken ct)
        {
            var contract = typeof(IIntegrationEventHandler<TEvent>);
            if (root.GetService<IServiceProviderIsService>()?.IsService(contract) == false)
            {
                return;
            }

            var implementations = root.GetService<HandlerCatalog>()?.For(contract);
            int count = implementations?.Length ?? 1;
            var failures = new DeliveryErrors();
            for (int index = 0; index < count; index++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var scope = root.CreateAsyncScope();
                    await using var lifetime = scope.ConfigureAwait(false);
                    var services = scope.ServiceProvider;
                    IIntegrationEventHandler<TEvent> handler;
                    if (implementations is not null)
                    {
                        handler = (IIntegrationEventHandler<TEvent>)services.GetRequiredService(implementations[index]);
                    }
                    else
                    {
                        // Explicit application registrations can be factories, instances or decorators.
                        var custom = services.GetServices<IIntegrationEventHandler<TEvent>>().ToArray();
                        count = custom.Length;
                        if (index >= count)
                        {
                            break;
                        }

                        handler = custom[index];
                    }

                    await InvokeAsync(services, handler, (TEvent)value, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
                {
                    ConsumerFailed(logger, value.Id, index);
                    failures.Record(ex);
                }
            }

            ct.ThrowIfCancellationRequested();
            failures.ThrowIfAny();
        }

        private static async Task InvokeAsync(
            IServiceProvider services, IIntegrationEventHandler<TEvent> handler, TEvent value, CancellationToken ct)
        {
            var inbox = services.GetService<IInboxStore>();
            var name = handler.GetType().FullName!;
            if (inbox is not null && await inbox.HasProcessedAsync(value.Id, name, ct).ConfigureAwait(false))
            {
                return;
            }

            ct.ThrowIfCancellationRequested();
            await handler.HandleAsync(value, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (inbox is not null)
            {
                await inbox.MarkProcessedAsync(value.Id, name, value.TenantId, typeof(TEvent).AssemblyQualifiedName!, ct)
                    .ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumer {Index} failed for event {Id}.")]
    private static partial void ConsumerFailed(ILogger logger, Guid id, int index);
}
