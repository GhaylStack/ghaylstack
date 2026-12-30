using System.Security.Cryptography;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Webhooks.Tests;

public sealed class WebhookDeliveryProtectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorruptOrAuthenticatedEmptySecretsStopBothDeliveryPaths(bool authenticatedEmpty)
    {
        var ct = TestContext.Current.CancellationToken;
        var ring = new EphemeralDataProtectionProvider();
        var protector = new WebhookSecretProtector(ring);
        var stored = authenticatedEmpty
            ? ring.CreateProtector("GhaylStack.Webhooks.SubscriptionSecret.v2").Protect(string.Empty)
            : "malformed!";
        var subscription = WebhookSubscription.Create("https://receiver.example.invalid/", ["Created"], stored);
        var tenant = new AppTenantInfo("north", "north", "north");
        var options = new DbContextOptionsBuilder<WebhookDbContext>()
            .UseInMemoryDatabase("webhook-guard", new InMemoryDatabaseRoot()).Options;
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Testing");
        WebhookDbContext Open(IMultiTenantContextAccessor<AppTenantInfo> context) =>
            new(context, options, Options.Create(new DatabaseOptions()), environment);

        await using var db = Open(new StaticMultiTenantContextAccessor<AppTenantInfo>(tenant));
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync(ct);
        var immediate = Substitute.For<IWebhookDeliveryService>();
        var handler = new TestWebhookSubscriptionCommandHandler(db, immediate, protector);
        var command = new TestWebhookSubscriptionCommand(subscription.Id);
        await Assert.ThrowsAsync<CryptographicException>(() => handler.Handle(command, ct).AsTask());
        Assert.Empty(immediate.ReceivedCalls());

        var accessor = new AsyncLocalMultiTenantContextAccessor<AppTenantInfo>();
        var previous = accessor.MultiTenantContext;
        var store = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        store.GetAsync("north").Returns(tenant);
        var services = new ServiceCollection();
        services.AddSingleton(store);
        services.AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(accessor);
        services.AddSingleton((IMultiTenantContextSetter)accessor);
        services.AddScoped(_ => Open(accessor));
        await using var provider = services.BuildServiceProvider();
        var clients = Substitute.For<IHttpClientFactory>();
        var job = new WebhookDispatchJob(provider.GetRequiredService<IServiceScopeFactory>(),
            clients, protector, NullLogger<WebhookDispatchJob>.Instance);

        await Assert.ThrowsAsync<CryptographicException>(() =>
            job.DispatchAsync(subscription.Id, "north", "Created", "{}", null, ct));
        Assert.Empty(clients.ReceivedCalls());
        Assert.Same(previous, accessor.MultiTenantContext);
        Assert.False(await db.Deliveries.AnyAsync(ct));
    }
}
