using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.InMemory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace Framework.Tests.Eventing;

public sealed class InMemoryEventBusTenantScopeTests
{
    [Fact]
    public async Task PublishAsync_Should_BeginTenantScope_WithEventTenantId_WhileHandlerRuns()
    {
        var tenant = new RecordingTenantScope();
        var probe = new TenantProbingHandler(tenant);
        using var root = new ServiceCollection()
            .AddSingleton<IEventTenantScope>(tenant)
            .AddSingleton<IIntegrationEventHandler<TenantScopedEvent>>(probe)
            .BuildServiceProvider();
        var bus = new InMemoryEventBus(root, NullLogger<InMemoryEventBus>.Instance, tenant);

        await bus.PublishAsync(new TenantScopedEvent("acme"), CancellationToken.None);

        tenant.BegunWith.ShouldHaveSingleItem().ShouldBe("acme");
        probe.ActiveAtDelivery.ShouldBeTrue();
        tenant.Active.ShouldBeFalse();
    }

    private sealed record TenantScopedEvent(string? TenantId) : IIntegrationEvent
    {
        public string Source => "tests";
        public string CorrelationId { get; } = Guid.CreateVersion7().ToString();
        public DateTime OccurredOnUtc { get; } = DateTime.UtcNow;
        public Guid Id { get; } = Guid.CreateVersion7();
    }

    private sealed class TenantProbingHandler(RecordingTenantScope scope)
        : IIntegrationEventHandler<TenantScopedEvent>
    {
        public bool ActiveAtDelivery { get; private set; }

        public Task HandleAsync(TenantScopedEvent item, CancellationToken ct = default)
        {
            ActiveAtDelivery = scope.Active;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingTenantScope : IEventTenantScope
    {
        public List<string?> BegunWith { get; } = [];
        public bool Active { get; private set; }

        public IDisposable Begin(string? tenantId)
        {
            BegunWith.Add(tenantId);
            Active = true;
            return new Lease(this);
        }

        private sealed class Lease(RecordingTenantScope owner) : IDisposable
        {
            public void Dispose() => owner.Active = false;
        }
    }
}
