using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Identity.Tests.Support;

/// <summary>Provides the real mapped tenant column and async query provider for service tests.</summary>
internal sealed class ScopedAccountStore(string tenant) : IAsyncLifetime
{
    private readonly IdentityAcceptanceStore _store = new();

    internal IdentityDbContext Database { get; private set; } = null!;

    internal IdentityDbContext OpenOtherTenant() => _store.Open("other");

    internal IMultiTenantContextAccessor<AppTenantInfo> Selection { get; } =
        new StaticMultiTenantContextAccessor<AppTenantInfo>(new AppTenantInfo(tenant, tenant) { IsActive = true });

    public async ValueTask InitializeAsync()
    {
        await _store.InitializeAsync();
        Database = _store.Open(Selection);
    }

    internal async Task BindAsync(UserManager<GhaylUser> manager, GhaylUser? user = null)
    {
        var normalizer = new UpperInvariantLookupNormalizer();
        manager.NormalizeName(Arg.Any<string>()).Returns(call => normalizer.NormalizeName(call.Arg<string>()));
        manager.NormalizeEmail(Arg.Any<string>()).Returns(call => normalizer.NormalizeEmail(call.Arg<string>()));
        manager.Users.Returns(Database.Users);
        if (user is null || Database.Users.Local.Any(item => item.Id == user.Id))
        {
            return;
        }

        user.NormalizedEmail = normalizer.NormalizeEmail(user.Email);
        user.NormalizedUserName = normalizer.NormalizeName(user.UserName);
        Database.Users.Add(user);
        await Database.SaveChangesAsync(TestContext.Current.CancellationToken);
        Database.Entry(user).Property<string>("TenantId").CurrentValue.ShouldBe(tenant);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (Database is not null)
            {
                await Database.DisposeAsync();
            }
        }
        finally
        {
            await _store.DisposeAsync();
        }
    }
}
