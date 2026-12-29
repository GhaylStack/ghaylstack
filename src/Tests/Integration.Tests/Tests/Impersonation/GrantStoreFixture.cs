using System.Collections.Concurrent;
using System.Security.Cryptography;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Multitenancy.Contracts;
using Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Integration.Tests.Tests.Impersonation;

// This collection owns its disposable server, including both PostgreSQL databases.
// The host's audit configuration is process-wide, so keep other collections out.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GrantStoreCollectionDefinition : ICollectionFixture<GhaylWebApplicationFactory>
{
    public const string Name = "PostgreSQL grant authority";
}

public sealed class GrantStoreFixture(GhaylWebApplicationFactory factory) : IAsyncLifetime
{
    internal const string Root = MultitenancyConstants.Root.Id;
    internal const string Dedicated = "grant-dedicated";
    internal const string Shared = "grant-shared";
    internal const string TargetRole = "GrantReader";
    private readonly EndAudits _audits = new();
    private readonly RejectClose _fault = new();
    private WebApplicationFactory<Program>? _peer;

    internal GhaylWebApplicationFactory Primary => factory;
    internal WebApplicationFactory<Program> Peer => _peer ?? throw new InvalidOperationException();
    internal string PrimaryConnection =>
        factory.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        var ct = deadline.Token;

        var dedicated = new NpgsqlConnectionStringBuilder(PrimaryConnection)
        {
            Database = $"grants_{Guid.NewGuid():N}"
        };
        await RegisterAsync(Shared, string.Empty, ct);
        await RegisterAsync(Dedicated, dedicated.ConnectionString, ct);
        string home = await DatabaseNameAsync(Root, ct);
        Assert.Equal(home, await DatabaseNameAsync(Shared, ct));
        Assert.NotEqual(home, dedicated.Database);
        Assert.Equal(dedicated.Database, await DatabaseNameAsync(Dedicated, ct));

        _peer = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAuditEnricher>(_audits);
            services.AddSingleton<ISaveChangesInterceptor>(_fault);
        }));
        Assert.NotSame(factory.Services.GetRequiredService<HybridCache>(), Peer.Services.GetRequiredService<HybridCache>());
    }

    public async ValueTask DisposeAsync()
    {
        if (_peer is not null) await _peer.DisposeAsync();
    }

    internal int EndCount(string actor) => _audits.Count(actor);
    internal void RejectCommit(Guid grantId) => _fault.Arm(grantId);
    internal bool WasRejected(Guid grantId) => _fault.Observed(grantId);

    private async Task RegisterAsync(string id, string connection, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var tenant = new AppTenantInfo(id, id, connection, $"{id}@example.test");
        var catalog = services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        Assert.True(await catalog.AddAsync(tenant).WaitAsync(ct));
        if (id == Dedicated)
        {
            await services.GetRequiredService<ITenantService>().MigrateTenantAsync(tenant, ct);
        }

        bool added = await WithTenantAsync(id, async provider =>
        {
            var roles = provider.GetRequiredService<RoleManager<GhaylRole>>();
            return (await roles.CreateAsync(new GhaylRole(TargetRole))).Succeeded;
        }, ct);
        Assert.True(added);
    }

    private Task<string> DatabaseNameAsync(string tenant, CancellationToken ct) =>
        WithDatabaseAsync(tenant, db => db.Database.SqlQuery<string>(
            $"SELECT current_database() AS \"Value\"").SingleAsync(ct), ct);

    internal Task<T> WithDatabaseAsync<T>(string tenant, Func<IdentityDbContext, Task<T>> operation, CancellationToken ct) =>
        WithTenantAsync(tenant, services => operation(services.GetRequiredService<IdentityDbContext>()), ct);

    internal async Task<T> WithTenantAsync<T>(string id, Func<IServiceProvider, Task<T>> operation, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var tenant = await services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>().GetAsync(id).WaitAsync(ct);
        Assert.Equal(id, tenant?.Id);
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previous = accessor.MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            return await operation(services);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    internal async Task<TokenResult> CreateAccountsAsync(string actor, string subject, string tenant, CancellationToken ct)
    {
        string password = RandomNumberGenerator.GetHexString(32) + "aA1!";
        string email = await CreateAsync(Root, actor, RoleConstants.Admin, password);
        await CreateAsync(tenant, subject, TargetRole, null);
        return await new AuthHelper(factory).GetTokenAsync(email, password, Root, ct);

        Task<string> CreateAsync(string store, string id, string role, string? secret) =>
            WithTenantAsync(store, async provider =>
            {
                var users = provider.GetRequiredService<UserManager<GhaylUser>>();
                var user = new GhaylUser
                {
                    Id = id, UserName = $"u{Guid.NewGuid():N}", Email = $"{id}@{store}.example.test",
                    FirstName = role, LastName = "Fixture", IsActive = true, EmailConfirmed = true, Locale = "ar"
                };
                var created = secret is null ? await users.CreateAsync(user) : await users.CreateAsync(user, secret);
                Assert.True(created.Succeeded);
                Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
                return user.Email;
            }, ct);
    }

    private sealed class EndAudits : IAuditEnricher
    {
        private readonly ConcurrentDictionary<string, int> _counts = new(StringComparer.Ordinal);
        internal int Count(string actor) => _counts.GetValueOrDefault(actor);

        public void Enrich(IAuditEvent auditEvent)
        {
            if (auditEvent.Payload is SecurityEventPayload
                { Action: SecurityAction.ImpersonationEnded, SubjectId: { } actor })
            {
                _counts.AddOrUpdate(actor, 1, static (_, count) => count + 1);
            }
        }
    }

    // Fail after the actual SQL update, while the transaction can still roll back.
    // Only the specifically armed grant in the peer host can trigger the fault.
    private sealed class RejectClose : SaveChangesInterceptor
    {
        private readonly ConcurrentDictionary<Guid, bool> _targets = new();
        internal void Arm(Guid id) => Assert.True(_targets.TryAdd(id, false));
        internal bool Observed(Guid id) => _targets.GetValueOrDefault(id);

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (!_targets.IsEmpty && result > 0 && eventData.Context is IdentityDbContext db
                && db.Database.CurrentTransaction is not null)
            {
                foreach (var row in db.ImpersonationGrants.Local)
                {
                    if (row.EndedAtUtc.HasValue && _targets.TryUpdate(row.Id, true, false))
                        throw new DbUpdateException("Test grant close failed before commit.");
                }
            }

            return ValueTask.FromResult(result);
        }
    }
}
