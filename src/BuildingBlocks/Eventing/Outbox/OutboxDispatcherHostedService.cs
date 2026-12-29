using GhaylStack.Framework.Eventing.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Eventing.Outbox;

public sealed partial class OutboxDispatcherHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<EventingOptions> options,
    ILogger<OutboxDispatcherHostedService> logger) : BackgroundService
{
    private readonly EventingOptions _settings = options?.Value ?? throw new ArgumentNullException(nameof(options));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.UseHostedServiceDispatcher)
        {
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await DispatchOutboxAsync(stoppingToken).ConfigureAwait(false);
                await WaitForNextCycleAsync(_settings.PollDelay, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping interrupts both a running drain and the delay between drains.
        }
    }

    private static async Task WaitForNextCycleAsync(TimeSpan delay, CancellationToken ct)
    {
        // Task.Delay limits the maximum timer duration. Preserve unusually long configured intervals.
        var slice = TimeSpan.FromDays(1);
        while (delay > slice)
        {
            await Task.Delay(slice, ct).ConfigureAwait(false);
            delay -= slice;
        }

        await Task.Delay(delay, ct).ConfigureAwait(false);
    }

    internal async Task DispatchOutboxAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<EventingDrainTarget> targets;
        try
        {
            var discovery = scopeFactory.CreateAsyncScope();
            await using var lifetime = discovery.ConfigureAwait(false);
            var provider = discovery.ServiceProvider.GetService<IEventingDrainTargetProvider>()
                ?? new SingleDatabaseDrainTargetProvider();
            targets = await provider.GetTargetsAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            DiscoveryFailed(logger);
            return;
        }

        for (int index = 0; index < targets.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DrainAsync(targets[index], ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
            {
                DrainFailed(logger, index);
            }
        }
    }

    private async Task DrainAsync(EventingDrainTarget target, CancellationToken ct)
    {
        var destination = scopeFactory.CreateAsyncScope();
        await using var lifetime = destination.ConfigureAwait(false);
        var selection = destination.ServiceProvider.GetService<IEventingDrainScope>();
        if (selection is null or NullEventingDrainScope && (target.TenantId is not null || target.ConnectionString is not null))
        {
            throw new InvalidOperationException("A dedicated event store requires a tenant-aware drain scope.");
        }

        using var active = selection?.Begin(target);
        var dispatcher = destination.ServiceProvider.GetRequiredService<OutboxDispatcher>();
        await dispatcher.DispatchAsync(ct).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Event store discovery failed. The next poll will retry.")]
    private static partial void DiscoveryFailed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Event store at position {Index} could not be drained.")]
    private static partial void DrainFailed(ILogger logger, int index);
}
