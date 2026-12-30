using System.Reflection;
using System.Text;
using System.Text.Json;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class OccurrenceBoundaryTests
{
    [Fact]
    public void A_multicast_factory_shares_one_pair_and_returns_the_last_target_result()
    {
        var received = new List<ParcelArrived>();
        Func<Guid, DateTimeOffset, ParcelArrived> factory = (id, time) => Record(id, time, 17);
        factory += (id, time) => Record(id, time, 42);

        DomainEvent result = DomainEvent.Create<DomainEvent>(factory: factory);

        Assert.Equal([17, 42], received.Select(item => item.ParcelNumber));
        Assert.Same(received[1], result);
        Assert.Equal(received[0].EventId, result.EventId);
        Assert.True(received[0].OccurredOnUtc.EqualsExact(result.OccurredOnUtc));

        ParcelArrived Record(Guid id, DateTimeOffset time, int number)
        {
            var item = new ParcelArrived(id, time, number);
            received.Add(item);
            return item;
        }
    }

    [Fact]
    public async Task Concurrent_callers_can_recover_from_nested_cancellation_and_complete_the_outer_occurrence()
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = Enumerable.Range(1, 8).Select(async number =>
        {
            await start.Task;
            return Recover(number);
        }).ToArray();

        start.SetResult();
        var results = await Task.WhenAll(calls);

        Assert.Distinct(results.SelectMany(pair => new[] { pair.Completed, pair.Canceled }));
    }

    private static (Guid Completed, Guid Canceled) Recover(int number)
    {
        using var source = new CancellationTokenSource();
        // A callback can report cancellation before its token has been signaled.
        var failure = new TaskCanceledException("Parcel lookup canceled", null, source.Token);
        var attempts = new List<Guid>();
        var completed = DomainEvent.Create((id, time) =>
        {
            var observed = Assert.Throws<TaskCanceledException>(() =>
                DomainEvent.Create<ParcelArrived>((nestedId, _) =>
                {
                    attempts.Add(nestedId);
                    throw failure;
                }));

            Assert.Same(failure, observed);
            Assert.Equal(source.Token, observed.CancellationToken);
            Assert.False(source.IsCancellationRequested);
            return new ParcelArrived(id, time, number);
        });

        Assert.Equal(number, completed.ParcelNumber);
        return (completed.EventId, Assert.Single(attempts));
    }

    [Fact]
    public void An_inherited_scope_survives_external_json_and_a_base_copy_prints_only_the_replacement_key()
    {
        const string expectedTenant = "  شمال  ";
        const string expectedCorrelation = " Trace ";
        const string message = """
            {
                "TenantId": "  شمال  ",
                "ParcelNumber": 709,
                "OccurredOnUtc": "2025-12-31T23:59:59.9999999-03:30",
                "EventId": "108c67cd-a6d9-11ee-8e7b-325096b39f47"
            }
            """;
        var original = JsonSerializer.Deserialize<ParcelArrived>(message);
        Assert.NotNull(original);
        DomainEvent recorded = original;
        var copy = recorded with { EventId = Guid.Empty, CorrelationId = expectedCorrelation };

        copy.Deconstruct(TenantId: out var tenant, CorrelationId: out var correlation,
            OccurredOnUtc: out var time, EventId: out var key);
        var expected = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromMinutes(-210)).AddTicks(-1);
        Assert.True(expected.EqualsExact(time));
        Assert.Equal(Guid.Empty, key);
        Assert.Equal(expectedTenant, tenant);
        Assert.Equal(expectedCorrelation, correlation);
        Assert.Null(original.CorrelationId);
        Assert.Equal(new Guid("108c67cd-a6d9-11ee-8e7b-325096b39f47"), original.EventId);

        var printed = copy.ToString();
        Assert.Contains(key.ToString("D"), printed, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedTenant, printed, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedCorrelation, printed, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(ParcelArrived.ParcelNumber), printed, StringComparison.Ordinal);

        var wire = JsonSerializer.SerializeToElement(Assert.IsType<ParcelArrived>(copy));
        Assert.Equal(709, wire.GetProperty("ParcelNumber").GetInt32());
        Assert.Equal(key, wire.GetProperty("EventId").GetGuid());
        Assert.True(expected.EqualsExact(wire.GetProperty("OccurredOnUtc").GetDateTimeOffset()));
        Assert.Equal(tenant, wire.GetProperty("TenantId").GetString());
        Assert.Equal(correlation, wire.GetProperty("CorrelationId").GetString());
    }

    [Fact]
    public void Metadata_inputs_and_read_only_views_agree_on_required_identity_and_optional_scope()
    {
        Type[] types = [typeof(Guid), typeof(DateTimeOffset), typeof(string), typeof(string)];
        string[] names = ["EventId", "OccurredOnUtc", "CorrelationId", "TenantId"];
        var constructor = typeof(DomainEvent).GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null, types: types, modifiers: null);
        Assert.NotNull(constructor);
        var inputs = constructor.GetParameters();
        var annotations = new NullabilityInfoContext();
        for (var index = 0; index < names.Length; index++)
        {
            var input = inputs[index];
            var property = typeof(IDomainEvent).GetProperty(names[index]);
            Assert.NotNull(property);
            Assert.False(property.CanWrite);
            Assert.Equal(names[index], input.Name);
            var optional = index >= 2;
            Assert.Equal(optional, input.IsOptional);
            Assert.Equal(optional, input.HasDefaultValue);
            var state = optional ? NullabilityState.Nullable : NullabilityState.NotNull;
            Assert.Equal(state, annotations.Create(input).ReadState);
            Assert.Equal(state, annotations.Create(property).ReadState);
            var member = typeof(DomainEvent).GetProperty(names[index]);
            Assert.NotNull(member);
            var metadata = annotations.Create(member);
            Assert.Equal(state, metadata.ReadState);
            Assert.Equal(state, metadata.WriteState);
            if (optional)
            {
                Assert.Null(input.DefaultValue);
            }
        }
    }

    [Fact]
    public void Event_owners_expose_a_non_nullable_collection_without_a_replacement_setter()
    {
        var pending = typeof(IHasDomainEvents).GetProperty(nameof(IHasDomainEvents.DomainEvents));
        Assert.NotNull(pending);
        Assert.False(pending.CanWrite);
        var metadata = new NullabilityInfoContext().Create(pending);
        Assert.Equal(typeof(IReadOnlyCollection<IDomainEvent>), metadata.Type);
        Assert.Equal(NullabilityState.NotNull, metadata.ReadState);
        Assert.Equal(NullabilityState.NotNull, Assert.Single(metadata.GenericTypeArguments).ReadState);
    }

    // Scope is inherited, so the serializer has to bind it outside this constructor.
    private sealed record ParcelArrived(Guid EventId, DateTimeOffset OccurredOnUtc, int ParcelNumber)
        : DomainEvent(EventId, OccurredOnUtc)
    {
        protected override bool PrintMembers(StringBuilder builder)
        {
            builder.Append(EventId);
            return true;
        }
    }
}
