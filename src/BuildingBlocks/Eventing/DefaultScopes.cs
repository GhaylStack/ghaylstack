using GhaylStack.Framework.Eventing.Abstractions;

namespace GhaylStack.Framework.Eventing;

internal sealed class EmptyLifetime : IDisposable
{
    internal static readonly EmptyLifetime Instance = new();

    public void Dispose()
    {
        // No ambient state was changed.
    }
}

public sealed class NullEventTenantScope : IEventTenantScope
{
    public IDisposable Begin(string? tenantId) => EmptyLifetime.Instance;
}

public sealed class NullEventingDrainScope : IEventingDrainScope
{
    public IDisposable Begin(EventingDrainTarget target) => EmptyLifetime.Instance;
}

public sealed class SingleDatabaseDrainTargetProvider : IEventingDrainTargetProvider
{
    public Task<IReadOnlyList<EventingDrainTarget>> GetTargetsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<EventingDrainTarget>>([new(null, null)]);
    }
}
