using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

internal sealed record Workload(string Name, int Batch, Func<int, ValueTask> Execute);
internal sealed record Delivery(Guid Id, DateTime OccurredOnUtc, string? TenantId,
    string CorrelationId, string Source) : IIntegrationEvent;

internal sealed class Receipt
{
    public int Activated;
    public int Delivered;
}

// The sole consumer observes the actual scope established by the production event bus.
internal sealed class Observer : IIntegrationEventHandler<Delivery>
{
    private readonly Receipt _receipt;
    private readonly string _tenant;

    public Observer(Receipt receipt, IMultiTenantContextAccessor<AppTenantInfo> context)
    {
        _receipt = receipt;
        _tenant = context.MultiTenantContext.TenantInfo is { IsActive: true } tenant
            ? tenant.Id : throw new InvalidOperationException("Inactive event tenant");
        receipt.Activated++;
    }

    public Task HandleAsync(Delivery item, CancellationToken ct = default)
    {
        if (item.TenantId != _tenant) throw new InvalidOperationException("Incorrect event tenant");
        _receipt.Delivered++;
        return Task.CompletedTask;
    }
}

internal sealed class Workloads(WebApplication app, Caller[] callers) : IDisposable
{
    private const string Status = "/api/v1/tenants/me/status";
    private const string Grants = "/api/v1/identity/permissions";
    private const string Catalog = Grants + "/catalog";
    private readonly HttpClient _http = app.GetTestClient();
    private readonly HybridCache _cache = app.Services.GetRequiredService<HybridCache>();
    private readonly IEventBus _bus = app.Services.GetRequiredService<IEventBus>();
    private readonly IEventSerializer _serializer = app.Services.GetRequiredService<IEventSerializer>();
    private readonly Receipt _receipt = app.Services.GetRequiredService<Receipt>();
    private readonly Delivery[] _events = callers.Select(c =>
        new Delivery(Guid.NewGuid(), DateTime.UtcNow, c.Tenant, "fixture", "probe")).ToArray();
    private readonly string[] _hot = callers.Select(c => c.Tenant + ":fixture:hot").ToArray();
    private readonly string[] _cold = callers.Select(c => c.Tenant + ":fixture:cold").ToArray();
    private readonly byte[][] _status = new byte[2][];
    private readonly byte[][] _grants = new byte[2][];
    private byte[] _catalog = [];
    private int _fills;
    private int _misses;
    private int _dispatched;

    public int CatalogSize { get; private set; }
    public string BodyHash => Convert.ToHexString(SHA256.HashData(
        _status.Concat(_grants).Append(_catalog).SelectMany(b => b).ToArray()));

    public async Task InitializeAsync()
    {
        _http.BaseAddress = new Uri("https://fixture.invalid");
        await ReadAsync(Catalog, null, HttpStatusCode.Unauthorized);
        for (var i = 0; i < callers.Length; i++)
        {
            var caller = callers[i];
            _status[i] = await ReadAsync(Status, caller);
            using var doc = JsonDocument.Parse(_status[i]);
            var item = doc.RootElement;
            Require(item.GetProperty("id").GetString() == caller.Tenant && item.GetProperty("isActive").GetBoolean(),
                "Tenant identity or activation");
            _grants[i] = await ReadAsync(Grants, caller);
            Require(JsonSerializer.Deserialize<string[]>(_grants[i]) is [var grant] && grant == caller.Permission,
                "Effective user grants");
            await _cache.SetAsync(_hot[i], i);
            await ReplayAsync(i);
        }
        var conflictingHeader = await ReadAsync(Status, callers[1], tenantHeader: callers[0].Tenant);
        Require(conflictingHeader.AsSpan().SequenceEqual(_status[1]), "Tenant header overrode caller");
        _catalog = await ReadAsync(Catalog, callers[0]);
        using var entries = JsonDocument.Parse(_catalog);
        var roles = entries.RootElement.EnumerateArray().ToArray();
        CatalogSize = roles.Length;
        Require(roles.Length > 1 && roles.All(r => !r.GetProperty("isRoot").GetBoolean()) &&
            roles.Any(r => r.GetProperty("name").GetString() == callers[0].Permission), "Permission catalog scope");
        await ReadAsync(Catalog, callers[1], HttpStatusCode.Forbidden);
        await VerifyAsync();
    }

    public Workload[] Cases =>
    [
        new("tenant_status", 1, i => CheckAsync(Status, i & 1, _status[i & 1])),
        new("user_permissions", 1, i => CheckAsync(Grants, i & 1, _grants[i & 1])),
        new("permission_catalog", 1, _ => CheckAsync(Catalog, 0, _catalog)),
        new("event_inbox_replay", 1, ReplayAsync),
        new("cache_hit", 1024, HitAsync),
        new("cache_remove_refill", 128, MissAsync)
    ];

    private async Task<byte[]> ReadAsync(string path, Caller? caller,
        HttpStatusCode expected = HttpStatusCode.OK, string? tenantHeader = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = caller?.Header;
        if (tenantHeader is not null) request.Headers.Add(MultitenancyConstants.Identifier, tenantHeader);
        using var response = await _http.SendAsync(request);
        if (response.StatusCode != expected)
            throw new InvalidOperationException($"{path} expected {(int)expected}, got {(int)response.StatusCode}");
        return await response.Content.ReadAsByteArrayAsync();
    }

    private async ValueTask CheckAsync(string path, int i, byte[] expected)
    {
        var body = await ReadAsync(path, callers[i]);
        Require(body.AsSpan().SequenceEqual(expected), "HTTP body drift");
    }

    private async ValueTask ReplayAsync(int index)
    {
        var message = _events[index & 1];
        var wire = _serializer.Serialize(message);
        var decoded = _serializer.Deserialize(wire, typeof(Delivery).AssemblyQualifiedName!);
        Require(message.Equals(decoded), "Event round trip");
        await _bus.PublishAsync(decoded!);
        _dispatched++;
    }

    private async ValueTask HitAsync(int index)
    {
        int i = index & 1;
        var value = await _cache.GetOrCreateAsync<int>(_hot[i],
            static _ => throw new InvalidOperationException("Unexpected cache miss"));
        Require(value == i, "Cache hit payload");
    }

    private async ValueTask MissAsync(int index)
    {
        int i = index & 1;
        await _cache.RemoveAsync(_cold[i]);
        var value = await _cache.GetOrCreateAsync(_cold[i], (Owner: this, Value: i), static (state, _) =>
        {
            state.Owner._fills++;
            return ValueTask.FromResult(state.Value);
        });
        _misses++;
        Require(value == i, "Cache refill payload");
    }

    public async Task VerifyAsync()
    {
        Require(_receipt.Activated == _dispatched && _receipt.Delivered == 2, "Event dispatch or inbox deduplication");
        Require(_fills == _misses, "Cache refill count");
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Require(services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
            .MultiTenantContext.TenantInfo is null, "Ambient tenant leak");
        var inbox = await services.GetRequiredService<EventingDbContext>().InboxMessages.ToListAsync();
        Require(inbox.Count == 2 && _events.All(e => inbox.Any(r => r.Id == e.Id && r.TenantId == e.TenantId)),
            "Incorrect inbox state");
    }

    private static void Require(bool valid, string contract)
    {
        if (!valid) throw new InvalidOperationException(contract);
    }

    public void Dispose() => _http.Dispose();
}
