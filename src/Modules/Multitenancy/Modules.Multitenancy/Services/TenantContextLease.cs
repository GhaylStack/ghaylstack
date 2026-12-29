using Finbuckle.MultiTenant.Abstractions;

namespace GhaylStack.Modules.Multitenancy.Services;

/// <summary>Restores the entire resolution, including the selected store and strategy.</summary>
internal sealed class TenantContextLease<TTenant> : IDisposable where TTenant : class, ITenantInfo
{
    private readonly IMultiTenantContext? _previous;
    private IMultiTenantContextSetter? _setter;

    private TenantContextLease()
    {
    }

    private TenantContextLease(IMultiTenantContextAccessor<TTenant>? accessor,
        IMultiTenantContextSetter setter, TTenant tenant)
    {
        _previous = accessor?.MultiTenantContext;
        _setter = setter;
        setter.MultiTenantContext = new MultiTenantContext<TTenant>(tenant);
    }

    public static IDisposable Unchanged { get; } = new TenantContextLease<TTenant>();

    public static IDisposable Enter(IMultiTenantContextAccessor<TTenant> accessor,
        IMultiTenantContextSetter setter, TTenant tenant)
        => new TenantContextLease<TTenant>(accessor, setter, tenant);

    public static IDisposable Enter(IMultiTenantContextSetter setter, TTenant tenant)
        => new TenantContextLease<TTenant>(setter as IMultiTenantContextAccessor<TTenant>, setter, tenant);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _setter, null) is { } setter)
        {
            setter.MultiTenantContext = _previous ?? new MultiTenantContext<TTenant>(null);
        }
    }
}
