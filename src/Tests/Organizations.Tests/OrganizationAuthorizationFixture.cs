using System.Data;
using System.Data.Common;
using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Organizations.Authorization;
using GhaylStack.Modules.Organizations.Data;
using GhaylStack.Modules.Organizations.Features.v1.GetOrganizationCapabilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using P = GhaylStack.Modules.Organizations.Contracts.Authorization.OrganizationsPermissions;

namespace Organizations.Tests;

internal sealed class OrganizationAuthorizationFixture : IDisposable
{
    internal const string Local = "acme";
    internal const string RoleLookup = nameof(IUserRoleService.GetUserRolesAsync);
    internal const string Read = "SQL";

    internal Guid Actor { get; } = Guid.NewGuid();
    internal ICurrentUser Caller { get; } = Substitute.For<ICurrentUser>();
    internal HashSet<string> Permissions { get; } = new(StringComparer.Ordinal)
    {
        P.View, P.AccessAll, P.ManageHierarchy, P.ManageMembers, P.ManageGrants
    };
    internal List<UserRoleDto> Roles { get; } = [new() { RoleName = RoleConstants.Admin, Enabled = true }];
    internal List<string> Calls { get; } = [];
    internal Func<string, Task> BeforeDecision { get; set; } = static _ => Task.CompletedTask;
    internal CancellationTokenSource Cancellation { get; } =
        CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    internal CancellationToken Token => Cancellation.Token;
    internal OrganizationsDbContext Db { get; }
    internal OrganizationAccess Access { get; }
    internal GetOrganizationCapabilitiesQueryHandler Handler { get; }
    internal Queue<object[]> Rows { get; } = new();
    internal List<(string Sql, object?[] Parameters)> Queries { get; } = [];

    internal OrganizationAuthorizationFixture(string? tenant = Local)
    {
        PermissionConstants.Register(P.All);
        var info = tenant is null ? null : new AppTenantInfo(tenant, tenant);
        var context = Substitute.For<IMultiTenantContext<AppTenantInfo>>();
        context.TenantInfo.Returns(info);
        ((IMultiTenantContext)context).TenantInfo.Returns(info);
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(context);
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(context);

        var options = new DbContextOptionsBuilder<OrganizationsDbContext>()
            .UseNpgsql().AddInterceptors(new OfflineConnection(), new OfflineReads(this)).Options;
        Db = new OrganizationsDbContext(accessor, options, Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
        Caller.IsAuthenticated().Returns(true);
        Caller.GetTenant().Returns(tenant);
        Caller.GetUserId().Returns(Actor);
        var permissions = Substitute.For<IUserPermissionService>();
        permissions.HasPermissionAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => DecideAsync(call.ArgAt<string>(0), call.ArgAt<string>(1),
                Permissions.Contains(call.ArgAt<string>(1)), call.Arg<CancellationToken>()));
        var roles = Substitute.For<IUserRoleService>();
        roles.GetUserRolesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => DecideAsync(call.Arg<string>(), RoleLookup, Roles, call.Arg<CancellationToken>()));

        Access = new OrganizationAccess(Db, Caller, permissions, roles, TimeProvider.System, []);
        Handler = new GetOrganizationCapabilitiesQueryHandler(Access, permissions);
    }

    private async Task<T> DecideAsync<T>(string actor, string check, T decision, CancellationToken token)
    {
        Assert.Equal(Actor.ToString(), actor);
        Assert.Equal(Token, token);
        Calls.Add(check);
        await BeforeDecision(check);
        token.ThrowIfCancellationRequested();
        return decision;
    }

    public void Dispose()
    {
        Db.Dispose();
        Cancellation.Dispose();
    }

    // Keep EF tenant filters and PostgreSQL translation. No server is configured or contacted.
    private sealed class OfflineConnection : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result) => throw new InvalidOperationException("Unexpected synchronous connection.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class OfflineReads(OrganizationAuthorizationFixture fixture) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Assert.Equal(fixture.Token, cancellationToken);
            fixture.Calls.Add(Read);
            var values = command.Parameters.Cast<DbParameter>().Select(p => p.Value).ToArray();
            fixture.Queries.Add((command.CommandText, values));
            Assert.Contains("TenantId", command.CommandText, StringComparison.Ordinal);
            Assert.Contains(fixture.Db.TenantInfo!.Id, values);

            object[] row = fixture.Rows.Dequeue();
            using var table = new DataTable { Locale = CultureInfo.InvariantCulture };
            foreach (var value in row)
                table.Columns.Add(null, value.GetType());
            table.Rows.Add(row);
            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
        }
    }
}
