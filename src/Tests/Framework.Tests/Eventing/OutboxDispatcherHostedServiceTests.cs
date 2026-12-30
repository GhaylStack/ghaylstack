using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Eventing.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Framework.Tests.Eventing;

public class OutboxDispatcherHostedServiceTests
{
    private static readonly EventingDrainTarget Default = new(null, null);
    private static readonly EventingDrainTarget Acme = new("acme", "Host=acme;Database=acme;Username=u;Password=p");

    [Fact]
    public async Task Drains_Once_Per_Target()
    {
        var store = EmptyStore();
        var trace = new RecordingDrainScope();

        await RunOneCycleAsync([Default, Acme], trace, store);

        trace.Visits.ShouldBe(new[] { Default, Acme });
        await AnyClaim(store.Received(2));
    }

    [Fact]
    public async Task Single_Target_Behaves_As_Before()
    {
        var store = EmptyStore();
        var trace = new RecordingDrainScope();

        await RunOneCycleAsync([Default], trace, store);

        trace.Visits.ShouldHaveSingleItem();
        await AnyClaim(store.Received(1));
    }

    [Fact]
    public async Task One_Unreachable_Database_Does_Not_Stop_The_Others()
    {
        var store = Substitute.For<IOutboxStore>();
        AnyClaim(store).Returns(
            _ => throw new InvalidOperationException("acme is down"),
            _ => Task.FromResult<IReadOnlyList<OutboxMessage>>([]));
        var trace = new RecordingDrainScope();

        await RunOneCycleAsync([Acme, Default], trace, store);

        trace.Visits.Count.ShouldBe(2);
        trace.Disposals.ShouldBe(2);
    }

    private static Task<IReadOnlyList<OutboxMessage>> AnyClaim(IOutboxStore store) =>
        store.ClaimBatchAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());

    private static IOutboxStore EmptyStore()
    {
        var store = Substitute.For<IOutboxStore>();
        AnyClaim(store).Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>([]));
        return store;
    }

    private static async Task RunOneCycleAsync(
        IReadOnlyList<EventingDrainTarget> targets,
        IEventingDrainScope drainScope,
        IOutboxStore store)
    {
        var plan = Substitute.For<IEventingDrainTargetProvider>();
        plan.GetTargetsAsync(Arg.Any<CancellationToken>()).Returns(targets);

        await using var root = new ServiceCollection()
            .AddSingleton(store)
            .AddSingleton(Substitute.For<IEventBus>())
            .AddSingleton<IEventSerializer, JsonEventSerializer>()
            .AddSingleton(plan)
            .AddSingleton(drainScope)
            .AddSingleton(Options.Create(new EventingOptions()))
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddScoped<OutboxDispatcher>()
            .BuildServiceProvider();

        using var worker = new OutboxDispatcherHostedService(
            root.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new EventingOptions()),
            NullLogger<OutboxDispatcherHostedService>.Instance);

        await worker.DispatchOutboxAsync(CancellationToken.None);
    }

    private sealed class RecordingDrainScope : IEventingDrainScope
    {
        public List<EventingDrainTarget> Visits { get; } = [];
        public int Disposals { get; private set; }

        public IDisposable Begin(EventingDrainTarget target)
        {
            Visits.Add(target);
            return new Visit(this);
        }

        private sealed class Visit(RecordingDrainScope trace) : IDisposable
        {
            public void Dispose() => trace.Disposals++;
        }
    }
}
