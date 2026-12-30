using System.Security.Claims;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Identity.Tests.Authorization;

internal sealed class FileGrantIdentityFixture : IAsyncDisposable
{
    public const string Local = "acme";
    public const string Root = "root";
    public const string Other = "other";
    public static readonly DateTimeOffset Now = new(2042, 2, 3, 4, 5, 6, TimeSpan.Zero);
    public static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly IdentityAcceptanceStore accounts = new();
    public string SubjectId { get; } = NewId();
    public string ActorId { get; } = NewId();
    public string SessionId { get; } = NewId();
    public string GrantId { get; } = NewId();
    public Clock Time { get; } = new();
    public Catalog Store { get; } = new();
    public PermissionProbe Permissions { get; } = new();
    public int AccountOpens { get; private set; }
    public int GrantResolutions { get; private set; }
    public Action<bool>? OnGrantChecked { get; set; }
    public List<(string Id, ImpersonationBinding Binding)> GrantChecks { get; } = [];
    public FileGrantSubject Ordinary => new(Local, SubjectId, Local, null, null, null, null, Now.AddMinutes(5));
    public FileGrantSubject Impersonated => Ordinary with { ActorId = ActorId, ActorTenantId = Local, GrantId = GrantId };

    public static string NewId() => "a" + Guid.NewGuid().ToString("D")[1..];

    public static AppTenantInfo Tenant(string id, bool active = true, DateTime? deadline = null, string connection = "") =>
        new(id, id, id)
        {
            IsActive = active,
            ValidUpto = deadline ?? Now.UtcDateTime.AddDays(1),
            ConnectionString = connection
        };

    public async ValueTask InitializeAsync()
    {
        await accounts.InitializeAsync().ConfigureAwait(true);
        await AddUserAsync(Local, SubjectId).ConfigureAwait(true);
    }

    public ValueTask DisposeAsync() => accounts.DisposeAsync();

    public async Task AddUserAsync(string tenant, string id)
    {
        using var db = accounts.Open(tenant);
        var name = $"test-{id}";
        db.Users.Add(new GhaylUser
        {
            Id = id,
            UserName = name,
            NormalizedUserName = name.ToUpperInvariant(),
            IsActive = true,
            EmailConfirmed = true
        });
        await db.SaveChangesAsync(Token).ConfigureAwait(true);
    }

    public async Task EditUserAsync(string tenant, string id, Action<GhaylUser> edit)
    {
        using var db = accounts.Open(tenant);
        edit(await db.Users.SingleAsync(user => user.Id == id, Token).ConfigureAwait(true));
        await db.SaveChangesAsync(Token).ConfigureAwait(true);
    }

    public async Task<Dictionary<string, object?>> ReadAccountStateAsync()
    {
        using var db = accounts.Open(Local);
        var user = await db.Users.SingleAsync(user => user.Id == SubjectId, Token).ConfigureAwait(true);
        return db.Entry(user).Properties.ToDictionary(property => property.Metadata.Name, property => property.CurrentValue);
    }

    public async Task AddSessionAsync(string id, string owner, bool revoked = false, bool expired = false)
    {
        using var db = accounts.Open(Local);
        var expiry = expired ? Now.UtcDateTime : Now.UtcDateTime.AddHours(1);
        var session = UserSession.Create(owner, NewId(), "192.0.2.1", "Synthetic client", expiry, sessionId: Guid.Parse(id));
        if (revoked)
            session.Revoke(tenantId: Local);
        db.UserSessions.Add(session);
        await db.SaveChangesAsync(Token).ConfigureAwait(true);
    }

    public Validator Open(Func<AppTenantInfo, DateTime, bool>? policy = null,
        int authorities = 1, bool cache = false, bool cacheFirst = false, bool statusOnly = false, bool inMemory = false)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDistributedMemoryCache();
        services.AddHybridCache();
        services.AddHttpContextAccessor();
        services.AddSingleton<TimeProvider>(Time);
        var multitenancy = services.AddMultiTenant<AppTenantInfo>();
        if (cache && cacheFirst)
            multitenancy.WithDistributedCacheStore(TimeSpan.FromMinutes(5));

        if (inMemory)
            multitenancy.WithInMemoryStore();
        else
        {
            if (authorities >= 1)
                services.AddSingleton<IMultiTenantStore<AppTenantInfo>>(Store);
            if (authorities == 2)
                services.AddSingleton<IMultiTenantStore<AppTenantInfo>>(new Catalog());
        }

        if (cache && !cacheFirst)
            multitenancy.WithDistributedCacheStore(TimeSpan.FromMinutes(5));

        services.AddScoped(sp =>
        {
            AccountOpens++;
            return accounts.Open(sp.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>());
        });
        services.AddScoped<IUserPermissionService>(sp =>
        {
            Permissions.Selection = sp.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
            Permissions.Browser = sp.GetRequiredService<IHttpContextAccessor>();
            return Permissions;
        });
        services.AddScoped<GrantDatabase>(_ => new GrantDatabase(accounts.Open(Local)));
        services.AddScoped(sp => new ImpersonationGrantService(sp.GetRequiredService<GrantDatabase>().Context,
            sp.GetRequiredService<HybridCache>(), Time));
        services.AddScoped<IImpersonationGrantService>(sp =>
        {
            GrantResolutions++;
            if (statusOnly)
                return new StatusOnly();
            return new ObservedAuthority(sp.GetRequiredService<ImpersonationGrantService>(), this);
        });
        Assert.Same(services, services.AddFileGrantIdentity(policy));
        return new Validator(services.BuildServiceProvider(validateScopes: true));
    }

    private sealed class GrantDatabase(IdentityDbContext context) : IAsyncDisposable
    {
        public IdentityDbContext Context => context;
        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    internal sealed class Validator : IAsyncDisposable
    {
        private readonly ServiceProvider provider;
        private readonly AsyncServiceScope scope;
        private readonly IMultiTenantContextSetter setter;
        private readonly IMultiTenantContextAccessor<AppTenantInfo> accessor;
        private readonly IMultiTenantContext<AppTenantInfo> original;
        private readonly IHttpContextAccessor browser;
        private readonly HttpContext? originalBrowser;
        private readonly IFileGrantIdentity identity;

        public Validator(ServiceProvider services)
        {
            provider = services;
            scope = services.CreateAsyncScope();
            accessor = scope.ServiceProvider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
            setter = scope.ServiceProvider.GetRequiredService<IMultiTenantContextSetter>();
            original = accessor.MultiTenantContext;
            browser = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            originalBrowser = browser.HttpContext;
            Select(Tenant(Local));
            identity = scope.ServiceProvider.GetRequiredService<IFileGrantIdentity>();
        }

        public AppTenantInfo? Selected => accessor.MultiTenantContext.TenantInfo;
        public HttpContext? Browser { get => browser.HttpContext; set => browser.HttpContext = value; }

        public void Select(AppTenantInfo? tenant) =>
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);

        public async Task AddCatalogEntryAsync(AppTenantInfo tenant)
        {
            var registered = scope.ServiceProvider.GetServices<IMultiTenantStore<AppTenantInfo>>();
            var store = Assert.Single(registered, item => item is not Catalog);
            await store.AddAsync(tenant).ConfigureAwait(true);
            Assert.True((await store.GetAsync(tenant.Id).ConfigureAwait(true))?.IsActive);
        }

        public async Task CreateGrantAsync(FileGrantSubject subject)
        {
            var service = scope.ServiceProvider.GetRequiredService<ImpersonationGrantService>();
            var input = new CreateGrantInput(subject.GrantId!, subject.ActorId!, null, subject.ActorTenantId!,
                subject.SubjectId, null, subject.HomeTenantId, "Synthetic acceptance check",
                Now.UtcDateTime.AddMinutes(-1), subject.ExpiresAt.UtcDateTime, null, null, null);
            await service.CreateAsync(input, Token).ConfigureAwait(true);
        }

        public async Task EndGrantAsync(string id)
        {
            var service = scope.ServiceProvider.GetRequiredService<ImpersonationGrantService>();
            Assert.NotNull(await service.MarkEndedByJtiAsync(id, Token).ConfigureAwait(true));
        }

        public async Task<ClaimsPrincipal?> ValidateAsync(FileGrantSubject subject, CancellationToken? token = null)
        {
            var selected = Selected;
            var request = Browser;
            try
            {
                return await identity.ValidateAsync(subject, token ?? Token).ConfigureAwait(true);
            }
            finally
            {
                Assert.Same(selected, Selected);
                Assert.Same(request, Browser);
            }
        }

        public ValueTask DisposeAsync()
        {
            setter.MultiTenantContext = original;
            Browser = originalBrowser;
            return DisposeServicesAsync();
        }

        private async ValueTask DisposeServicesAsync()
        {
            await scope.DisposeAsync().ConfigureAwait(true);
            await provider.DisposeAsync().ConfigureAwait(true);
        }
    }

    internal sealed class Clock : TimeProvider
    {
        public DateTimeOffset Instant { get; set; } = Now;
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    internal sealed class Catalog : IMultiTenantStore<AppTenantInfo>
    {
        public Dictionary<string, AppTenantInfo> Entries { get; } = new()
        {
            [Local] = Tenant(Local),
            [Root] = Tenant(Root),
            [Other] = Tenant(Other)
        };
        public int Lookups { get; private set; }
        public Action? OnLookup { get; set; }

        public Task<AppTenantInfo?> GetAsync(string id)
        {
            Lookups++;
            OnLookup?.Invoke();
            return Task.FromResult(Entries.GetValueOrDefault(id));
        }

        public Task<AppTenantInfo?> GetByIdentifierAsync(string identifier) => GetAsync(identifier);
        public Task<bool> AddAsync(AppTenantInfo tenantInfo) => throw new NotSupportedException();
        public Task<bool> UpdateAsync(AppTenantInfo tenantInfo) => throw new NotSupportedException();
        public Task<bool> RemoveAsync(string identifier) => throw new NotSupportedException();
        public Task<IEnumerable<AppTenantInfo>> GetAllAsync() => throw new NotSupportedException();
        public Task<IEnumerable<AppTenantInfo>> GetAllAsync(int take, int skip) => throw new NotSupportedException();
    }

    internal sealed class PermissionProbe : IUserPermissionService
    {
        public IMultiTenantContextAccessor<AppTenantInfo>? Selection { get; set; }
        public IHttpContextAccessor? Browser { get; set; }
        public Func<bool> Check { get; set; } = () => false;
        public List<(string? Tenant, string UserId, string Permission, HttpContext? Request)> Calls { get; } = [];

        public Task<bool> HasPermissionAsync(string userId, string permission, CancellationToken cancellationToken = default)
        {
            Calls.Add((Selection?.MultiTenantContext.TenantInfo?.Id, userId, permission, Browser?.HttpContext));
            return Task.FromResult(Check());
        }

        public Task<List<string>?> GetPermissionsAsync(string userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task InvalidatePermissionCacheAsync(string userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class ObservedAuthority(IImpersonationGrantAuthority service,
        FileGrantIdentityFixture fixture) : StatusOnly, IImpersonationGrantAuthority
    {
        public async Task<bool> IsUnavailableAsync(string jti, ImpersonationBinding expected, CancellationToken ct)
        {
            fixture.GrantChecks.Add((jti, expected));
            var unavailable = await service.IsUnavailableAsync(jti, expected, ct).ConfigureAwait(true);
            fixture.OnGrantChecked?.Invoke(unavailable);
            return unavailable;
        }

        public Task<bool> TryEndActiveAsync(string jti, ImpersonationBinding expected, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<bool> CloseCreatedAsync(Guid id, string jti, ImpersonationBinding expected, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private class StatusOnly : IImpersonationGrantService
    {
        public Task<bool> IsRevokedOrEndedAsync(string jti, CancellationToken ct = default) => Task.FromResult(false);
        public Task<ImpersonationGrantDto> CreateAsync(CreateGrantInput input, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<ImpersonationGrantDto?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<ImpersonationGrantDto?> MarkEndedByJtiAsync(string jti, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<ImpersonationGrantDto> RevokeAsync(Guid id, string revokedByUserId, string? revokedByUserName,
            string? reason, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ImpersonationGrantDto>> ListAsync(ImpersonationGrantStatus? status,
            string? impersonatedTenantId, string? actorUserId, int take, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
