using System.Data.Common;
using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Authorization;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

internal sealed class PermissionReadScope : IAsyncDisposable
{
    internal const string Tenant = "north";
    internal const string Subject = "reviewer";
    internal const string Read = "Permissions.Documents.Read";
    internal static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _request;
    private readonly QueryObservation _observation = new();

    internal DefaultHttpContext Http { get; } = new();
    internal IServiceProvider Services => _request.ServiceProvider;
    internal IdentityDbContext Database => Services.GetRequiredService<IdentityDbContext>();
    internal IUserPermissionService Permissions => Services.GetRequiredService<IUserPermissionService>();
    internal HybridCache Cache => Services.GetRequiredService<HybridCache>();
    internal IReadOnlyList<bool> Rows => _observation.Rows;

    internal PermissionReadScope(string store = Tenant, bool foldSubject = false)
    {
        _connection.Open();
        var selection = new StaticMultiTenantContextAccessor<AppTenantInfo>(new(Tenant, Tenant));
        var requests = Substitute.For<IHttpContextAccessor>();
        requests.HttpContext.Returns(Http);
        Http.RequestAborted = Token;
        Http.User = Principal(Subject, Tenant);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridCache();
        services.AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(selection);
        services.AddSingleton(requests);
        services.AddScoped(_ => Open(store, foldSubject));
        services.AddIdentityCore<GhaylUser>().AddRoles<GhaylRole>().AddEntityFrameworkStores<IdentityDbContext>();
        services.AddScoped<IUserPermissionService, UserPermissionService>();
        services.AddScoped<IUserService, UserService>();
        services.AddSingleton(Substitute.For<IUserRegistrationService>());
        services.AddSingleton(Substitute.For<IUserProfileService>());
        services.AddSingleton(Substitute.For<IUserStatusService>());
        services.AddSingleton(Substitute.For<IUserRoleService>());
        services.AddSingleton(Substitute.For<IUserPasswordService>());
        services.AddAuthorizationBuilder().AddRequiredPermissionPolicy();
        _provider = services.BuildServiceProvider(validateScopes: true);
        _request = _provider.CreateAsyncScope();
    }

    internal static ClaimsPrincipal Principal(string alias, string home) =>
        new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, Subject),
            new Claim("sub", alias),
            new Claim(ClaimConstants.Tenant, home)
        ], "Bearer"));

    internal async Task GrantAsync()
    {
        var db = Database;
        await db.Database.EnsureCreatedAsync(Token);
        var role = new GhaylRole("Reviewers");
        db.Users.Add(new GhaylUser { Id = Subject, UserName = Subject, IsActive = true });
        db.Roles.Add(role);
        db.UserRoles.Add(new IdentityUserRole<string> { UserId = Subject, RoleId = role.Id });
        db.RoleClaims.Add(new GhaylRoleClaim
        {
            RoleId = role.Id,
            ClaimType = ClaimConstants.Permission,
            ClaimValue = Read
        });
        await db.SaveChangesAsync(Token);
        db.ChangeTracker.Clear();
        _observation.Rows.Clear();
    }

    private IdentityDbContext Open(string store, bool foldSubject)
    {
        var context = new StaticMultiTenantContextAccessor<AppTenantInfo>(new(store, store));
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlite(_connection).AddInterceptors(_observation).Options;
        var environment = Substitute.For<IHostEnvironment>();
        var settings = Options.Create(new DatabaseOptions());
        return foldSubject
            ? new FoldedSubjectStore(context, options, settings, environment)
            : new IdentityDbContext(context, options, settings, environment);
    }

    // This separate SQLite model deliberately returns a case-insensitive match.
    // The ordinary store retains its own model and production collation.
    private sealed class FoldedSubjectStore(
        IMultiTenantContextAccessor<AppTenantInfo> tenant,
        DbContextOptions<IdentityDbContext> options,
        IOptions<DatabaseOptions> settings,
        IHostEnvironment environment) : IdentityDbContext(tenant, options, settings, environment)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            base.OnModelCreating(builder);
            builder.Entity<GhaylUser>().Property(user => user.Id).UseCollation("NOCASE");
        }
    }

    private sealed class QueryObservation : DbCommandInterceptor
    {
        internal List<bool> Rows { get; } = [];

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            Rows.Add(result.HasRows);
            return ValueTask.FromResult(result);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _request.DisposeAsync();
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
