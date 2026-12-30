using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;

namespace Integration.Tests.Tests.Roles;

/// <summary>
/// Regression coverage for <c>GET /api/v1/identity/permissions/catalog</c>. The endpoint is
/// the SPA's source of truth for which permissions exist in the host — a stale or missing
/// catalog is the root cause of the "N enabled / M total" drift bug the editor used to
/// show before the endpoint was added.
/// </summary>
[Collection(GhaylCollectionDefinition.Name)]
public sealed class PermissionCatalogTests
{
    private const string CatalogPath = TestConstants.IdentityBasePath + "/permissions/catalog";
    private readonly AuthHelper _auth;
    private readonly GhaylWebApplicationFactory _factory;

    public PermissionCatalogTests(GhaylWebApplicationFactory factory)
    {
        _auth = new AuthHelper(factory);
        _factory = factory;
    }

    [Fact]
    public async Task Catalog_PreservesPublishedV1FieldsAndLabels()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var entries = await client.GetFromJsonAsync<List<PermissionCatalogEntryDto>>(CatalogPath);
        entries.ShouldNotBeNull();
        entries.Count.ShouldBe(108);

        // Independent observation of all built-in public contracts at 8ba1565.
        // Compare six fields per entry without coupling this canary to module discovery order.
        var records = entries.OrderBy(e => e.Name, StringComparer.Ordinal)
            .Select(e => string.Join('\t', e.Name, e.Description, e.Resource, e.Action,
                e.IsBasic ? "1" : "0", e.IsRoot ? "1" : "0"));
        var payload = Encoding.UTF8.GetBytes(string.Join('\n', records));
        Convert.ToHexString(SHA256.HashData(payload)).ShouldBe(
            "5938A8A41FEE04E4574D5F500C63E8D78DBC87506A899DD986EE9E24DA3455F9");
    }

    [Fact]
    public async Task Catalog_Should_ReturnOk_When_CallerHasRolesView()
    {
        using var client = await _auth.CreateRootAdminClientAsync();

        var response = await client.GetAsync(CatalogPath);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Catalog_Should_ReturnEveryRegisteredAdminPermission_When_TenantIsRoot()
    {
        using var client = await _auth.CreateRootAdminClientAsync();

        var catalog = await client.GetFromJsonAsync<List<PermissionCatalogEntryDto>>(CatalogPath);

        catalog.ShouldNotBeNull();

        // Root tenant sees Admin ∪ Root — the same union RolePermissionSyncer applies,
        // so any divergence means editor and syncer disagree on what's grantable.
        var expected = PermissionConstants.Admin
            .Concat(PermissionConstants.Root)
            .DistinctBy(p => p.Name)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        var actual = catalog.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        actual.ShouldBe(expected, ignoreOrder: true);

        // Drift bug guard: the SPA once saw ~25 Identity permissions while the server held 70+.
        // This canary count catches a regression that returns just one module's slice.
        catalog.Count.ShouldBeGreaterThan(25);
    }

    [Fact]
    public async Task Catalog_Should_ShapeEachEntry_With_AllRequiredFields()
    {
        using var client = await _auth.CreateRootAdminClientAsync();

        var catalog = await client.GetFromJsonAsync<List<PermissionCatalogEntryDto>>(CatalogPath);

        catalog.ShouldNotBeNull();
        catalog.ShouldNotBeEmpty();
        foreach (var entry in catalog)
        {
            entry.Name.ShouldNotBeNullOrWhiteSpace();
            entry.Description.ShouldNotBeNullOrWhiteSpace();
            entry.Resource.ShouldNotBeNullOrWhiteSpace();
            entry.Action.ShouldNotBeNullOrWhiteSpace();
            entry.Name.ShouldBe(
                $"Permissions.{entry.Resource}.{entry.Action}",
                "DTO Name must equal `Permissions.{Resource}.{Action}` so the SPA's grouping logic stays correct.");
        }
    }

    [Fact]
    public async Task Catalog_Should_Return401_When_NotAuthenticated()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);

        var response = await client.GetAsync(CatalogPath);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
