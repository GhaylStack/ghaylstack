using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Data;
using Integration.Tests.Infrastructure;
using Integration.Tests.Tests.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Integration.Tests.Tests.Multitenancy;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class TenantDirectoryPageTests(GhaylWebApplicationFactory host)
{
    private const string DirectoryPath = TestConstants.TenantsBasePath + "/";
    private const string RolesPath = TestConstants.IdentityBasePath + "/roles";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task DirectoryKeepsTiesAcrossPagesAndNeverReturnsStoredConnections()
    {
        using var root = await new AuthHelper(host).CreateRootAdminClientAsync(_ct);
        using var scope = host.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
        var logger = catalog.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Command>>();
        var diagnostics = Assert.IsType<DiagnosticListener>(logger.DiagnosticSource);
        var key = Guid.NewGuid().ToString("N")[..10];
        var marker = Guid.NewGuid().ToString("N");
        var name = $"  Directory {key}  ";
        var first = Row("a", name, "middle");
        var second = Row("b", name, "last");
        var unnamed = Row("c", null, "top");
        second.Issuer = $"issuer-{key}";
        try
        {
            // Separate inserts guarantee reverse insertion order even when EF sorts a batch by key.
            foreach (var item in new[] { second, first, unnamed })
            {
                catalog.TenantInfo.Add(item);
                await catalog.SaveChangesAsync(_ct);
            }

            // The fixture is shared. Locate just our window using the database's own collation.
            var source = catalog.TenantInfo.AsNoTracking();
            var byName = await source.OrderBy(t => t.Name).ThenBy(t => t.Id).Select(t => t.Id).ToArrayAsync(_ct);
            var byConnection = await source.OrderByDescending(t => t.ConnectionString).Select(t => t.Id).ToArrayAsync(_ct);
            var start = Array.IndexOf(byName, first.Id) + 1;
            Assert.Equal(second.Id, byName[start]);
            await CheckRowAsync(first, start);
            await CheckRowAsync(second, start + 1);
            await CheckRowAsync(second, start, "unknown,%2Bname,-Id");
            await CheckRowAsync(first, start + 1, "unknown,%2Bname,-Id");
            await CheckRowAsync(unnamed, Array.IndexOf(byName, unnamed.Id) + 1);
            var final = await PageAsync<TenantDto>(root, $"{DirectoryPath}?pageNumber=1000000&pageSize=1",
                marker, byName.Length, byName.Length);
            Assert.Equal(byName[^1], Assert.Single(final.Items).Id);
            foreach (var row in new[] { first, second, unnamed })
            {
                await CheckRowAsync(row, Array.IndexOf(byConnection, row.Id) + 1, "-ConnectionString");
                var intact = await source.AnyAsync(t => t.Id == row.Id && t.ConnectionString == row.ConnectionString, _ct);
                Assert.True(intact);
            }

            async Task CheckRowAsync(AppTenantInfo expected, int number, string? sort = null)
            {
                var path = $"{DirectoryPath}?pageNumber={number}&pageSize=1";
                var reads = new DirectoryReads(host.Services.GetRequiredService<IHttpContextAccessor>());
                using var subscription = diagnostics.Subscribe(reads, static e => e == RelationalEventId.CommandExecuted.Name);
                var page = await PageAsync<TenantDto>(root, sort is null ? path : $"{path}&sort={sort}", marker, number, byName.Length);
                reads.CheckProjection();
                var actual = Assert.Single(page.Items);
                var hasConnection = actual.ConnectionString is not null;
                Assert.False(hasConnection);
                Assert.Equal(expected.Id, actual.Id);
                Assert.Equal(expected.Name, actual.Name);
                Assert.Equal(expected.AdminEmail, actual.AdminEmail);
                Assert.Equal(expected.Issuer, actual.Issuer);
                Assert.Equal(expected.IsActive, actual.IsActive);
                Assert.Equal(expected.ValidUpto, actual.ValidUpto);
            }
        }
        finally
        {
            // The synthetic identifiers differ from their IDs. Clean up by primary key even on cancellation.
            var ids = new[] { first.Id, second.Id, unnamed.Id };
            await catalog.TenantInfo.Where(t => ids.Contains(t.Id)).ExecuteDeleteAsync(CancellationToken.None);
        }

        AppTenantInfo Row(string suffix, string? title, string order) => new($"page-{key}-{suffix}", $"alias-{key}-{suffix}", title)
        {
            AdminEmail = $"{suffix}-{key}@example.invalid",
            ConnectionString = $"{order}-{marker}",
            IsActive = false,
            ValidUpto = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
    }

    [Fact]
    public async Task DirectoryAndRoleListsEnforceTheirOwnGrants()
    {
        using var anonymous = host.CreateClient();
        anonymous.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);
        await DeniedAsync(anonymous, DirectoryPath, HttpStatusCode.Unauthorized);

        var auth = new AuthHelper(host);
        using var root = await auth.CreateRootAdminClientAsync(_ct);
        var user = await IdentityUserSeeder.CreateLoginableUserAsync(host, root, "reader");
        using var reader = await auth.CreateAuthenticatedClientAsync(user.Email, user.Password, ct: _ct);
        var grants = await reader.GetFromJsonAsync<string[]>($"{TestConstants.IdentityBasePath}/permissions", _ct);
        Assert.NotNull(grants);
        Assert.Contains(IdentityPermissions.Roles.View, grants);
        Assert.DoesNotContain(IdentityPermissions.Roles.Create, grants);
        Assert.DoesNotContain(IdentityPermissions.Roles.Update, grants);
        Assert.DoesNotContain(IdentityPermissions.Roles.Delete, grants);
        await DeniedAsync(reader, DirectoryPath, HttpStatusCode.Forbidden);
        using var allowed = await reader.GetAsync(RolesPath, _ct);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        using var revoke = await root.PostAsJsonAsync($"{TestConstants.IdentityBasePath}/users/{user.UserId}/roles",
            new { userId = user.UserId, userRoles = new[] { new { roleName = RoleConstants.Basic, enabled = false } } }, _ct);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        await DeniedAsync(reader, RolesPath, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TenantAdminSeesOnlyLocalRoleMatchesAndCannotListTheDirectory()
    {
        var auth = new AuthHelper(host);
        using var root = await auth.CreateRootAdminClientAsync(_ct);
        var key = Guid.NewGuid().ToString("N")[..10];
        var id = $"page-{key}";
        var email = $"admin-{key}@example.com";
        using var create = await root.PostAsJsonAsync(TestConstants.TenantsBasePath,
            new { id, name = $"Directory {key}", connectionString = (string?)null,
                adminEmail = email, adminPassword = TestConstants.DefaultPassword, issuer = $"{id}.issuer" }, _ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        await TenantProvisioningWait.WaitForProvisioningAsync(root, id);
        using var admin = await LoginAsync();
        await DeniedAsync(admin, DirectoryPath, HttpStatusCode.Forbidden);

        var term = $"MiXeD-{key} %_ تجربة";
        var foreign = await AddRoleAsync(root, $"PageRoot-{key}", term);
        var last = await AddRoleAsync(admin, $"PageZ-{key}", term);
        var first = await AddRoleAsync(admin, $"PageA-{key}", $"start {term} end");
        await AddRoleAsync(admin, $"PageM-{key}", $"MiXeD-{key} XY تجربة");
        const string claim = IdentityPermissions.Groups.View;
        var permissionsPath = $"{TestConstants.IdentityBasePath}/{first.Id}/permissions";
        using var grant = await admin.PutAsJsonAsync(permissionsPath, new { roleId = first.Id, permissions = new[] { claim } }, _ct);
        Assert.Equal(HttpStatusCode.OK, grant.StatusCode);
        var assigned = (await admin.GetFromJsonAsync<RoleDto>(permissionsPath, _ct))?.Permissions;
        Assert.NotNull(assigned);
        Assert.Contains(claim, assigned);

        var search = Uri.EscapeDataString($"  mixed-{key} %_ تجربة  ");
        var path = $"{RolesPath}?search={search}&sort=-Name&pageSize=1&pageNumber=";
        var listed = Assert.Single((await PageAsync<RoleDto>(admin, path + "1", claim, 1, 2)).Items);
        var other = await PageAsync<RoleDto>(root, path + "1", claim, 1, 1);
        var two = await PageAsync<RoleDto>(admin, path + "2", claim, 2, 2);
        var end = await PageAsync<RoleDto>(admin, path + "3", claim, 3, 2);
        Assert.Equal(first.Id, listed.Id);
        Assert.Equal(first.Description, listed.Description);
        Assert.Null(listed.Permissions);
        Assert.Equal(last.Id, Assert.Single(two.Items).Id);
        Assert.Equal(foreign.Id, Assert.Single(other.Items).Id);
        Assert.Empty(end.Items);

        async Task<HttpClient> LoginAsync()
        {
            // The new admin may become visible just after provisioning reports completion.
            for (int attempt = 1; attempt < 10; attempt++)
            {
                try { return await auth.CreateAuthenticatedClientAsync(email, TestConstants.DefaultPassword, id, _ct); }
                catch (HttpRequestException) { await Task.Delay(1000, _ct); }
            }
            return await auth.CreateAuthenticatedClientAsync(email, TestConstants.DefaultPassword, id, _ct);
        }
    }

    private async Task<RoleDto> AddRoleAsync(HttpClient client, string name, string description)
    {
        using var response = await client.PostAsJsonAsync(RolesPath, new { id = string.Empty, name, description }, _ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<RoleDto>(await response.Content.ReadFromJsonAsync<RoleDto>(_ct));
    }

    private async Task DeniedAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path, _ct);
        Assert.Equal(status, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync(_ct);
        var leaked = raw.Contains(TestConstants.RootAdminEmail, StringComparison.OrdinalIgnoreCase)
            || raw.Contains("\"items\"", StringComparison.OrdinalIgnoreCase);
        Assert.False(leaked);
    }

    private async Task<PagedResult<T>> PageAsync<T>(HttpClient client, string path, string forbidden, int number, int total)
    {
        using var response = await client.GetAsync(path, _ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync(_ct);
        // Never pass the body or a stored connection value to assertion diagnostics.
        var leaked = new[] { forbidden, "\"identifier\"", "\"plan\"", "\"quotaLimits\"" }
            .Any(token => raw.Contains(token, StringComparison.OrdinalIgnoreCase));
        Assert.False(leaked);
        var page = Assert.IsType<PagedResult<T>>(JsonSerializer.Deserialize<PagedResult<T>>(raw, JsonSerializerOptions.Web));
        Assert.Equal(number, page.PageNumber);
        Assert.Equal(1, page.PageSize);
        Assert.Equal((long)total, page.TotalCount);
        Assert.Equal(total, page.TotalPages);
        Assert.Equal(number > 1, page.HasPrevious);
        Assert.Equal(number < total, page.HasNext);
        return page;
    }

    private sealed class DirectoryReads(IHttpContextAccessor http) : IObserver<KeyValuePair<string, object?>>
    {
        private readonly ConcurrentQueue<string[]> _columns = new();
        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (http.HttpContext is null
                || value.Value is not CommandExecutedEventData { Context: TenantDbContext, Result: DbDataReader reader, IsAsync: true } data
                || !data.Command.CommandText.Contains("\"Tenants\"", StringComparison.Ordinal)
                || data.Command.CommandText.Contains("WHERE", StringComparison.OrdinalIgnoreCase)) return;
            // Ignore tenant resolution by identifier. Inspect result labels only, never row values.
            _columns.Enqueue(Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).Order(StringComparer.Ordinal).ToArray());
        }

        internal void CheckProjection() => Assert.Collection(_columns,
            count => Assert.Single(count),
            rows => Assert.Equal(new[] { "AdminEmail", "Id", "IsActive", "Issuer", "Name", "ValidUpto" }, rows));

        public void OnCompleted() { /* The subscription belongs to a single request. */ }
        public void OnError(Exception error) { /* Missing reads fail CheckProjection. */ }
    }
}
