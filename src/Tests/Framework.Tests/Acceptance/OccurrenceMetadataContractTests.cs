using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Domain;
using Mediator;
using Xunit;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class OccurrenceMetadataContractTests
{
    private static readonly Guid RecordedId = new("f623a756-9d01-4990-b794-b9b961c95b0f");
    private static readonly DateTimeOffset RecordedTime =
        new DateTimeOffset(2025, 3, 7, 6, 15, 12, TimeSpan.FromMinutes(330)).AddTicks(7_654_321);

    [Fact]
    public void Identical_payloads_receive_independent_occurrences()
    {
        var first = CaptureOccurrence(8);
        var second = CaptureOccurrence(8);

        Assert.NotEqual(first.EventId, second.EventId);
    }

    [Fact]
    public void Method_group_inference_supports_records_with_only_required_metadata()
    {
        static RecountRequested Request(Guid id, DateTimeOffset instant) => new(id, instant);

        RecountRequested result = DomainEvent.Create(factory: Request);

        Assert.NotEqual(Guid.Empty, result.EventId);
        Assert.Equal(TimeSpan.Zero, result.OccurredOnUtc.Offset);
        Assert.Null(result.CorrelationId);
        Assert.Null(result.TenantId);
    }

    [Fact]
    public void Nested_creation_keeps_both_occurrences_independent()
    {
        StockCount? inner = null;
        var outer = CaptureOccurrence(31, () => inner = CaptureOccurrence(12));

        Assert.NotNull(inner);
        Assert.NotEqual(inner.EventId, outer.EventId);
        Assert.Equal(12, inner.Count);
        Assert.Equal(31, outer.Count);
    }

    [Fact]
    public async Task Concurrent_callers_keep_their_own_callback_results_and_distinct_keys()
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = Enumerable.Range(0, 32).Select(async index =>
        {
            await start.Task;
            return CaptureOccurrence(index);
        }).ToArray();

        start.SetResult();
        var results = await Task.WhenAll(calls);

        Assert.Distinct(results.Select(item => item.EventId));
        Assert.Equal(Enumerable.Range(0, calls.Length), results.Select(item => item.Count));
    }

    [Fact]
    public void A_stored_occurrence_returned_as_the_base_type_is_authoritative()
    {
        var stored = new StockCount(Guid.Empty, RecordedTime, -3, "  β  ");
        var calls = 0;
        DomainEvent result = DomainEvent.Create<DomainEvent>(factory: (id, instant) =>
        {
            calls++;
            Assert.NotEqual(Guid.Empty, id);
            Assert.Equal(TimeSpan.Zero, instant.Offset);
            return stored;
        });

        Assert.Equal(1, calls);
        Assert.Same(stored, result);
        Assert.Equal(-3, Assert.IsType<StockCount>(result).Count);
        AssertMetadata(result, Guid.Empty, RecordedTime, "  β  ", null);
    }

    [Fact]
    public void Interface_only_notifications_cannot_be_factory_result_types()
    {
        // Closing the public method at runtime lets us exercise an otherwise invalid call site.
        Func<Func<Guid, DateTimeOffset, DomainEvent>, DomainEvent> create = DomainEvent.Create<DomainEvent>;
        var definition = create.Method.GetGenericMethodDefinition();
        Assert.Throws<ArgumentException>(() => definition.MakeGenericMethod(typeof(LocalNotice)));
    }

    [Fact]
    public void Missing_callback_is_rejected_with_the_public_argument_name()
    {
        var error = Assert.Throws<ArgumentNullException>("factory",
            () => DomainEvent.Create<StockCount>(factory: null!));

        Assert.Null(error.InnerException);
    }

    [Fact]
    public void A_callback_that_returns_null_completes_once()
    {
        var calls = 0;
        var result = DomainEvent.Create<StockCount>((_, _) =>
        {
            calls++;
            return null!;
        });

        Assert.Null(result);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Callback_failure_escapes_unchanged_without_a_retry()
    {
        var cause = new FormatException("Synthetic input");
        var failure = new InvalidOperationException("Count unavailable", cause);
        failure.Data["position"] = 17;

        var observed = CaptureFailure(failure);

        Assert.Same(cause, observed.InnerException);
        Assert.Equal(17, observed.Data["position"]);
    }

    [Fact]
    public void Cancellation_retains_the_original_token_and_cause()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var cause = new TimeoutException("Synthetic timeout");
        var cancellation = new OperationCanceledException("Stopped", cause, source.Token);

        var observed = CaptureFailure(cancellation);

        Assert.Equal(source.Token, observed.CancellationToken);
        Assert.Same(cause, observed.InnerException);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "")]
    [InlineData("", null)]
    [InlineData("  β  ", null)]
    [InlineData(null, "  North  ")]
    [InlineData("Case", "case")]
    [InlineData("  A-Ω  ", "T-δ\t")]
    public void Recorded_scope_and_payload_survive_flat_concrete_json(string? correlation, string? tenant)
    {
        var original = new StockCount(Guid.Empty, RecordedTime, -3, correlation, tenant);
        AssertMetadata(original, Guid.Empty, RecordedTime, correlation, tenant);

        var json = JsonSerializer.SerializeToElement(original);
        string[] fields = ["CorrelationId", "Count", "EventId", "OccurredOnUtc", "TenantId"];
        Assert.Equal(fields, json.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(Guid.Empty, json.GetProperty("EventId").GetGuid());
        AssertExactTime(RecordedTime, json.GetProperty("OccurredOnUtc").GetDateTimeOffset());
        Assert.Equal(correlation, json.GetProperty("CorrelationId").GetString());
        Assert.Equal(tenant, json.GetProperty("TenantId").GetString());
        Assert.Equal(-3, json.GetProperty("Count").GetInt32());

        var restored = json.Deserialize<StockCount>();
        Assert.NotNull(restored);
        Assert.Equal(original, restored);
        Assert.Equal(-3, restored.Count);
        AssertMetadata(restored, Guid.Empty, RecordedTime, correlation, tenant);
    }

    [Fact]
    public void Base_copies_preserve_derived_state_and_change_only_requested_members()
    {
        DomainEvent original = new StockCount(Guid.Empty, RecordedTime, -3, "  β  ");
        var scoped = original with { TenantId = "north" };
        var replay = scoped with { EventId = RecordedId, OccurredOnUtc = default, CorrelationId = null };
        var changed = Assert.IsType<StockCount>(original) with { Count = 4 };

        Assert.Equal(-3, Assert.IsType<StockCount>(original).Count);
        Assert.Equal(-3, Assert.IsType<StockCount>(scoped).Count);
        Assert.Equal(-3, Assert.IsType<StockCount>(replay).Count);
        Assert.Equal(4, changed.Count);
        AssertMetadata(original, Guid.Empty, RecordedTime, "  β  ", null);
        AssertMetadata(scoped, Guid.Empty, RecordedTime, "  β  ", "north");
        AssertMetadata(replay, RecordedId, default, null, "north");
        AssertMetadata(changed, Guid.Empty, RecordedTime, "  β  ", null);
    }

    [Fact]
    public void Equality_distinguishes_each_field_and_concrete_type_but_equates_the_same_instant()
    {
        var value = new StockCount(RecordedId, RecordedTime, 10, "trace", "west");
        var otherOffset = RecordedTime.ToOffset(TimeSpan.FromHours(-4));
        DomainEvent equivalent = new StockCount(RecordedId, otherOffset, 10, "trace", "west");
        var known = new HashSet<DomainEvent> { value };

        AssertMetadata(equivalent, RecordedId, otherOffset, "trace", "west");
        Assert.Equal<DomainEvent>(value, equivalent);
        Assert.Equal(value.GetHashCode(), equivalent.GetHashCode());
        Assert.Contains(equivalent, known);
        DomainEvent[] different =
        [
            value with { EventId = Guid.Empty },
            value with { OccurredOnUtc = RecordedTime.AddTicks(1) },
            value with { CorrelationId = "Trace" },
            value with { TenantId = "West" },
            value with { Count = 11 },
            new StockCorrection(RecordedId, RecordedTime, 10, "trace", "west")
        ];
        foreach (var candidate in different)
        {
            Assert.NotEqual<DomainEvent>(value, candidate);
            Assert.DoesNotContain(candidate, known);
        }
    }

    [Fact]
    public void Derived_records_can_omit_scope_and_payload_from_their_printed_members()
    {
        DomainEvent restricted = new RestrictedCount(RecordedId, RecordedTime, "private-tenant", "private-count");
        var text = restricted.ToString();

        Assert.Contains("withheld", text, StringComparison.Ordinal);
        Assert.DoesNotContain("private-tenant", text, StringComparison.Ordinal);
        Assert.DoesNotContain("private-count", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_independent_owner_accepts_a_direct_notification_and_controls_its_pending_state()
    {
        IDomainEvent pending = new LocalNotice();
        INotification notification = pending;
        IHasDomainEvents owner = new IndependentOwner(pending);
        IReadOnlyCollection<IDomainEvent> view = owner.DomainEvents;

        var created = DomainEvent.Create((id, instant) => new StockCount(id, instant, 9));

        Assert.Same(notification, Assert.Single(view));
        Assert.NotSame(created, pending);
        AssertNotification(pending, RecordedId, RecordedTime, null, "local");
        Action clear = owner.ClearDomainEvents;
        clear();
        Assert.Empty(owner.DomainEvents);
    }

    private static StockCount CaptureOccurrence(int count, Action? beforeReturn = null)
    {
        var calls = 0;
        StockCount? produced = null;
        var suppliedId = Guid.Empty;
        DateTimeOffset suppliedTime = default;
        var callerThread = Environment.CurrentManagedThreadId;
        var before = DateTimeOffset.UtcNow;
        var result = DomainEvent.Create((id, instant) =>
        {
            var entry = DateTimeOffset.UtcNow;
            calls++;
            Assert.Equal(callerThread, Environment.CurrentManagedThreadId);
            Assert.NotEqual(Guid.Empty, id);
            Assert.Equal(4, id.Version);
            Assert.Equal(0x80, id.ToByteArray()[8] & 0xc0);
            Assert.Equal(TimeSpan.Zero, instant.Offset);
            Assert.InRange(instant, before, entry);
            suppliedId = id;
            suppliedTime = instant;
            beforeReturn?.Invoke();
            produced = new StockCount(id, instant, count, "batch", "north");
            return produced;
        });

        Assert.Equal(1, calls);
        Assert.Same(produced, result);
        IDomainEvent occurrence = result;
        INotification notification = occurrence;
        Assert.Same(result, notification);
        Assert.Equal(count, result.Count);
        AssertMetadata(result, suppliedId, suppliedTime, "batch", "north");
        return result;
    }

    private static TException CaptureFailure<TException>(TException error) where TException : Exception
    {
        var calls = 0;
        var observed = Assert.Throws<TException>(() => DomainEvent.Create<StockCount>((_, _) =>
        {
            calls++;
            throw error;
        }));
        Assert.Equal(1, calls);
        Assert.Same(error, observed);
        return observed;
    }

    private static void AssertMetadata(DomainEvent value, Guid id, DateTimeOffset instant,
        string? correlation, string? tenant)
    {
        AssertNotification(value, id, instant, correlation, tenant);
        var (actualId, actualTime, actualCorrelation, actualTenant) = value;
        Assert.Equal(id, actualId);
        AssertExactTime(instant, actualTime);
        Assert.Equal(correlation, actualCorrelation);
        Assert.Equal(tenant, actualTenant);
    }

    private static void AssertNotification(IDomainEvent occurrence, Guid id, DateTimeOffset instant,
        string? correlation, string? tenant)
    {
        Assert.Equal(id, occurrence.EventId);
        AssertExactTime(instant, occurrence.OccurredOnUtc);
        Assert.Equal(correlation, occurrence.CorrelationId);
        Assert.Equal(tenant, occurrence.TenantId);
    }

    private static void AssertExactTime(DateTimeOffset expected, DateTimeOffset actual)
    {
        Assert.Equal(expected.Ticks, actual.Ticks);
        Assert.Equal(expected.Offset, actual.Offset);
    }

    private sealed record StockCount(Guid EventId, DateTimeOffset OccurredOnUtc, int Count,
        string? CorrelationId = null, string? TenantId = null)
        : DomainEvent(TenantId: TenantId, OccurredOnUtc: OccurredOnUtc, EventId: EventId, CorrelationId: CorrelationId);

    private sealed record StockCorrection(Guid EventId, DateTimeOffset OccurredOnUtc, int Count,
        string? CorrelationId, string? TenantId)
        : DomainEvent(EventId, OccurredOnUtc, CorrelationId, TenantId);

    private sealed record RecountRequested(Guid EventId, DateTimeOffset OccurredOnUtc)
        : DomainEvent(EventId, OccurredOnUtc);

    private sealed record RestrictedCount(Guid EventId, DateTimeOffset OccurredOnUtc, string? TenantId, string Payload)
        : DomainEvent(EventId, OccurredOnUtc, TenantId: TenantId)
    {
        protected override bool PrintMembers(StringBuilder builder)
        {
            builder.Append("withheld");
            return true;
        }
    }

    private sealed class LocalNotice : IDomainEvent
    {
        public Guid EventId => RecordedId;
        public DateTimeOffset OccurredOnUtc => RecordedTime;
        public string? CorrelationId => null;
        public string? TenantId => "local";
    }

    private sealed class IndependentOwner(IDomainEvent initial) : IHasDomainEvents
    {
        private readonly List<IDomainEvent> _pending = [initial];
        public IReadOnlyCollection<IDomainEvent> DomainEvents => _pending.AsReadOnly();
        public void ClearDomainEvents() => _pending.Clear();
    }
}
