using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Inbox;
using GhaylStack.Framework.Eventing.InMemory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace Framework.Tests.Eventing;

public sealed class InMemoryEventBusHandlerIsolationTests
{
    [Fact]
    public async Task PublishAsync_Should_RunEveryHandler_And_StillThrow_When_AnEarlierHandlerFails()
    {
        var rejected = new FailingHandler(failuresLeft: 1);
        var accepted = new CountingHandler();
        var inbox = new RecordingInbox();
        using var root = BuildProvider(inbox, rejected, accepted);
        var bus = CreateBus(root);
        var item = new TestEvent();

        Func<Task> publish = () => bus.PublishAsync(item);
        var failure = await publish.ShouldThrowAsync<InvalidOperationException>();

        failure.Message.ShouldBe("store rejected the delete");
        accepted.Calls.ShouldBe(1);
        inbox.Entries.ShouldContain((item.Id, accepted.GetType().FullName!));
        inbox.Entries.ShouldNotContain((item.Id, rejected.GetType().FullName!));
    }

    [Fact]
    public async Task PublishAsync_Should_ReRunOnlyTheFailedHandler_When_TheEventIsRetried()
    {
        var retrying = new FailingHandler(failuresLeft: 1);
        var successful = new CountingHandler();
        using var root = BuildProvider(new RecordingInbox(), retrying, successful);
        var bus = CreateBus(root);
        var item = new TestEvent();
        Task Attempt() => bus.PublishAsync(item);

        await Should.ThrowAsync<InvalidOperationException>(Attempt);
        await Attempt();

        successful.Calls.ShouldBe(1);
        retrying.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task PublishAsync_Should_ThrowAggregateException_When_SeveralHandlersFail()
    {
        using var root = BuildProvider(
            new RecordingInbox(),
            new FailingHandler(failuresLeft: 1),
            new SecondFailingHandler(),
            new CountingHandler());
        var bus = CreateBus(root);
        Func<Task> publish = () => bus.PublishAsync(new TestEvent());

        var failures = await publish.ShouldThrowAsync<AggregateException>();

        failures.InnerExceptions.Count.ShouldBe(2);
    }

    [Fact]
    public async Task PublishAsync_Should_GiveEachHandlerAFreshScope_So_AFailedHandlersPendingChangesAreNotSavedByTheNext()
    {
        var saved = new List<string>();
        using var root = new ServiceCollection()
            .AddSingleton<IInboxStore>(new RecordingInbox())
            .AddSingleton(saved)
            .AddScoped<UnitOfWork>()
            .AddScoped<IIntegrationEventHandler<TestEvent>, StagesThenThrowsHandler>()
            .AddScoped<IIntegrationEventHandler<TestEvent>, SavesStagedHandler>()
            .BuildServiceProvider();
        var bus = CreateBus(root);

        await Should.ThrowAsync<InvalidOperationException>(() => bus.PublishAsync(new TestEvent()));

        saved.ShouldBe(new[] { "saved-by-second" });
    }

    private static ServiceProvider BuildProvider(
        IInboxStore inbox,
        params IIntegrationEventHandler<TestEvent>[] handlers)
    {
        var registrations = new ServiceCollection().AddSingleton(inbox);
        foreach (var instance in handlers)
        {
            registrations.AddSingleton(instance);
        }

        return registrations.BuildServiceProvider();
    }

    private static InMemoryEventBus CreateBus(ServiceProvider root) =>
        new(root, NullLogger<InMemoryEventBus>.Instance, new InertTenantScope());

    private sealed class InertTenantScope : IEventTenantScope
    {
        public IDisposable Begin(string? tenantId) => new Lease();

        private sealed class Lease : IDisposable
        {
            public void Dispose() { }
        }
    }

    private sealed class TestEvent : IIntegrationEvent
    {
        public Guid Id { get; } = Guid.CreateVersion7();
        public DateTime OccurredOnUtc { get; } = DateTime.UtcNow;
        public string CorrelationId { get; } = Guid.CreateVersion7().ToString();
        public string? TenantId => "acme";
        public string Source => "tests";
    }

    private sealed class RecordingInbox : IInboxStore
    {
        public HashSet<(Guid EventId, string Handler)> Entries { get; } = [];

        public Task<bool> HasProcessedAsync(Guid eventId, string handlerName, CancellationToken ct = default) =>
            Task.FromResult(Entries.Contains((eventId, handlerName)));

        public Task MarkProcessedAsync(
            Guid eventId,
            string handlerName,
            string? tenantId,
            string eventType,
            CancellationToken ct = default)
        {
            Entries.Add((eventId, handlerName));
            return Task.CompletedTask;
        }
    }

    private sealed class FailingHandler(int failuresLeft) : IIntegrationEventHandler<TestEvent>
    {
        public int Calls { get; private set; }

        public async Task HandleAsync(TestEvent item, CancellationToken ct = default)
        {
            var attempt = ++Calls;
            await Task.Yield();
            if (attempt <= failuresLeft)
            {
                throw new InvalidOperationException("store rejected the delete");
            }
        }
    }

    private sealed class CountingHandler : IIntegrationEventHandler<TestEvent>
    {
        public int Calls { get; private set; }

        public Task HandleAsync(TestEvent item, CancellationToken ct = default)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private sealed class SecondFailingHandler : IIntegrationEventHandler<TestEvent>
    {
        public async Task HandleAsync(TestEvent item, CancellationToken ct = default)
        {
            await Task.Yield();
            throw new InvalidOperationException("second handler failed");
        }
    }

    private sealed class UnitOfWork
    {
        public List<string> Staged { get; } = [];
    }

    private sealed class StagesThenThrowsHandler(UnitOfWork pending) : IIntegrationEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent item, CancellationToken ct = default)
        {
            pending.Staged.Add("partial-from-failed-handler");
            throw new InvalidOperationException("failed before saving");
        }
    }

    private sealed class SavesStagedHandler(UnitOfWork pending, List<string> saved)
        : IIntegrationEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent item, CancellationToken ct = default)
        {
            pending.Staged.Add("saved-by-second");
            saved.AddRange(pending.Staged);
            return Task.CompletedTask;
        }
    }
}
