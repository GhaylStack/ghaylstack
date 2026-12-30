using System.Linq.Expressions;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.v1.CreateTenant;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Features.v1.CreateTenant;
using GhaylStack.Modules.Multitenancy.Provisioning;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.Extensions;
using Xunit;

namespace Multitenancy.Tests;

public sealed class TenantEnrollmentBoundaryTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FailureBeforeReservationDiscardsOnlyTheFailedGeneration(bool cancel, bool replaced)
    {
        using var services = Services();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var buffer = services.GetRequiredService<ITenantInitialPasswordBuffer>();
        var store = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        var successor = Guid.NewGuid().ToString("N");
        store.GetAsync("alpha").Returns(async _ =>
        {
            if (replaced)
            {
                buffer.Store("ALPHA", successor);
            }

            if (cancel)
            {
                await cancellation.CancelAsync().ConfigureAwait(false);
            }

            return (AppTenantInfo?)null;
        });

        var provisioning = new TenantProvisioningService(null!, store, null!, null!,
            NullLogger<TenantProvisioningService>.Instance);
        var handler = Handler(provisioning, buffer);
        var command = Command();
        Task AttemptAsync() => handler.Handle(command, cancellation.Token).AsTask();
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(AttemptAsync);
        }
        else
        {
            await Assert.ThrowsAsync<NotFoundException>(AttemptAsync);
        }

        Assert.Equal(replaced ? successor : null, buffer.TryConsume("Alpha"));
        Assert.Null(buffer.TryConsume("alpha"));
    }

    [Fact]
    public async Task DispatchFailureAfterReservationKeepsExactlyOneHandoff()
    {
        var ct = TestContext.Current.CancellationToken;
        using var services = Services();
        var buffer = services.GetRequiredService<ITenantInitialPasswordBuffer>();
        var store = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        store.GetAsync("alpha").Returns(new AppTenantInfo("alpha", "Alpha", string.Empty, "a@example.invalid", null));
        await using var db = NewDatabase();
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);

        // Support either existing storage mode without changing global Hangfire state.
        var scopes = Substitute.For<IServiceScopeFactory>();
        scopes.CreateScope().Returns(_ => throw new InvalidOperationException("Inline worker unavailable."));
        var jobs = Substitute.For<IJobService>();
        jobs.Enqueue(Arg.Any<Expression<Func<TenantProvisioningJob, Task>>>())
            .Returns(_ => throw new InvalidOperationException("Queue acknowledgement unavailable."));
        var provisioning = new TenantProvisioningService(db, store, jobs, scopes,
            NullLogger<TenantProvisioningService>.Instance);
        var handler = Handler(provisioning, buffer);
        var command = Command();

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(command, ct).AsTask());
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Equal(1, await db.TenantProvisionings.AsNoTracking().CountAsync(t => t.TenantId == "alpha", ct));
        Assert.Equal(command.AdminPassword, buffer.TryConsume("alpha"));
        Assert.Null(buffer.TryConsume("alpha"));
    }

    private static TenantDbContext NewDatabase()
        => new(new DbContextOptionsBuilder<TenantDbContext>().UseSqlite("Data Source=:memory:").Options);

    private static ServiceProvider Services()
    {
        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        new MultitenancyModule().ConfigureServices(host);
        return host.Services.BuildServiceProvider();
    }

    private static CreateTenantCommand Command() => new("alpha", "Alpha", string.Empty, "a@example.invalid",
        Guid.NewGuid().ToString("N"), null, "base");

    private static CreateTenantCommandHandler Handler(
        TenantProvisioningService provisioning, ITenantInitialPasswordBuffer buffer)
    {
        var catalog = Substitute.For<ITenantService>();
        catalog.CreateAsync("alpha", "Alpha", string.Empty, "a@example.invalid", null, "base",
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns("alpha");
        var mediator = Substitute.For<IMediator>();
        var term = new PlanTermResponse(Guid.NewGuid(), "base", "Base", default, 1, 0m, "USD");
        mediator.ReturnsForAll<ValueTask<PlanTermResponse>>(_ => new(term));
        return new CreateTenantCommandHandler(catalog, provisioning, buffer, mediator,
            Substitute.For<IOutboxWriter>(), Options.Create(new TenantBillingOptions()), TimeProvider.System);
    }
}
