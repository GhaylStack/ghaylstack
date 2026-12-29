namespace GhaylStack.Framework.Eventing.Abstractions;

public interface IEventTenantScope
{
    IDisposable Begin(string? tenantId);

    async Task ExecuteAsync(string? tenantId, Func<CancellationToken, Task> action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ct.ThrowIfCancellationRequested();
        using var lifetime = Begin(tenantId);
        await action(ct).ConfigureAwait(false);
    }
}

public sealed record EventingDrainTarget(string? TenantId, string? ConnectionString)
{
    // Do not include the database connection in diagnostic formatting.
    public override string ToString() => ConnectionString is null ? "Default database" : "Dedicated database";
}

public interface IEventingDrainScope
{
    IDisposable Begin(EventingDrainTarget target);
}

public interface IEventingDrainTargetProvider
{
    Task<IReadOnlyList<EventingDrainTarget>> GetTargetsAsync(CancellationToken ct = default);
}
