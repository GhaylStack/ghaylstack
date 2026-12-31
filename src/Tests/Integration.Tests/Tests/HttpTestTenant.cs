using Integration.Tests.Infrastructure;

namespace Integration.Tests.Tests;

internal static class HttpTestTenant
{
    internal static async Task<HttpClient> CreateAdminAsync(HttpClient root, AuthHelper auth, string id, CancellationToken ct)
    {
        var adminEmail = $"{id}@example.com";
        using var response = await root.PostAsJsonAsync(TestConstants.TenantsBasePath, new
        {
            id, name = id, adminEmail, adminPassword = TestConstants.DefaultPassword, issuer = id
        }, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        await TenantProvisioningWait.WaitForProvisioningAsync(root, id);
        return await auth.CreateAuthenticatedClientAsync(adminEmail, TestConstants.DefaultPassword, id, ct);
    }
}
