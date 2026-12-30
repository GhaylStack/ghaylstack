using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Identity.Tests.Acceptance;

public sealed class UserCountQuotaGaugeProviderTests
{
    [Fact]
    public void ConstructionRequiresAUserManager() =>
        Assert.Throws<ArgumentNullException>("userManager", () => new UserCountQuotaGaugeProvider(null!));

    [Fact]
    public async Task InvalidSelectorsAndCancellationNeverAccessTheUserStore()
    {
        using var users = Substitute.For<UserManager<GhaylUser>>(
            Substitute.For<IUserStore<GhaylUser>>(), null, null, null, null, null, null, null, null);
        var gauge = new UserCountQuotaGaugeProvider(users);
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancelled.CancelAsync();

        async Task ReadAsync(string selector, CancellationToken cancellation)
        {
            await gauge.GetCurrentAsync(selector, cancellation);
        }

        foreach (var token in new[] { TestContext.Current.CancellationToken, cancelled.Token })
        {
            await Assert.ThrowsAsync<ArgumentNullException>("tenantId",
                () => ReadAsync(null!, token));
            foreach (var empty in new[] { "", " ", "\t\r\n", "\u00a0" })
            {
                await Assert.ThrowsAsync<ArgumentException>("tenantId",
                    () => ReadAsync(empty, token));
            }
        }

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ReadAsync("acme", cancelled.Token));
        Assert.Equal(cancelled.Token, error.CancellationToken);
        _ = users.DidNotReceive().Users;
    }

    [Theory]
    [InlineData("acme")]
    [InlineData("globex")]
    [InlineData(null)]
    public async Task ExplicitTenantSelectsPersistedAccountsWithoutChangingTheAmbientFilter(string? ambient)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var store = new IdentityAcceptanceStore();
        await store.InitializeAsync();
        await SeedAsync(store, ct);

        var services = new ServiceCollection().AddLogging()
            .AddScoped(sp => store.Open(sp.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()));
        services.AddMultiTenant<AppTenantInfo>().WithInMemoryStore();
        services.AddIdentityCore<GhaylUser>().AddRoles<GhaylRole>().AddEntityFrameworkStores<IdentityDbContext>();
        await using var root = services.BuildServiceProvider(validateScopes: true);
        await using var scope = root.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var setter = provider.GetRequiredService<IMultiTenantContextSetter>();
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var previous = accessor.MultiTenantContext;
        try
        {
            var selected = new MultiTenantContext<AppTenantInfo>(
                ambient is null ? null : new AppTenantInfo(ambient, ambient) { IsActive = true });
            setter.MultiTenantContext = selected;
            var db = provider.GetRequiredService<IdentityDbContext>();
            var users = provider.GetRequiredService<UserManager<GhaylUser>>();
            var gauge = new UserCountQuotaGaugeProvider(users);
            Assert.Equal(QuotaResource.Users, gauge.Resource);
            Assert.Equal(ambient, db.TenantInfo?.Id);
            Assert.Equal(2L, await gauge.GetCurrentAsync("acme", ct));
            Assert.Equal(1L, await gauge.GetCurrentAsync("globex", ct));
            Assert.Equal(0L, await gauge.GetCurrentAsync("ACME", ct));
            Assert.Equal(0L, await gauge.GetCurrentAsync(" acme ", ct));
            Assert.Equal(0L, await gauge.GetCurrentAsync("missing", ct));

            await using (var writer = store.Open("globex"))
            {
                // Identity deletion deactivates an account. Only removing the stored row frees its slot.
                var account = await writer.Users.SingleAsync(ct);
                account.Deactivate(tenantId: "globex");
                await writer.SaveChangesAsync(ct);
                Assert.Equal(1L, await gauge.GetCurrentAsync("globex", ct));
                writer.Users.Remove(account);
                await writer.SaveChangesAsync(ct);
            }

            Assert.Equal(0L, await gauge.GetCurrentAsync("globex", ct));
            Assert.Equal(2L, await gauge.GetCurrentAsync("acme", ct));
            Assert.Empty(db.ChangeTracker.Entries());
            Assert.Same(selected, accessor.MultiTenantContext);
            if (ambient is not null)
            {
                string[] expected = ambient == "acme" ? ["first", "second"] : [];
                Assert.Equal(expected, await users.Users.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(ct));
            }
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private static async Task SeedAsync(IdentityAcceptanceStore store, CancellationToken ct)
    {
        await using var acme = store.Open("acme");
        acme.Users.AddRange(
            new GhaylUser { Id = "first", IsActive = true, EmailConfirmed = true },
            new GhaylUser { Id = "second", IsActive = false });
        await acme.SaveChangesAsync(ct);

        await using var globex = store.Open("globex");
        globex.Users.Add(new GhaylUser { Id = "third", IsActive = true });
        await globex.SaveChangesAsync(ct);
    }
}
