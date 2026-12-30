using System;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using GhaylStack.Framework.Core.Domain;
using Mediator;
using Xunit;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed record AcceptanceStockCounted(
    Guid EventId,
    DateTimeOffset OccurredOnUtc,
    string? CorrelationId,
    string? TenantId,
    int Count)
    : DomainEvent(EventId, OccurredOnUtc, CorrelationId, TenantId);

public sealed class EventValueContractTests
{
    private static readonly Guid KnownId = new("dc559235-3a64-4788-937a-95b496e75e3b");
    private static readonly DateTimeOffset KnownTime =
        new DateTimeOffset(2024, 2, 29, 23, 58, 45, TimeSpan.FromMinutes(345)).AddTicks(1234567);

    private sealed record Opened(Guid EventId, DateTimeOffset OccurredOnUtc)
        : DomainEvent(EventId, OccurredOnUtc);

    [Fact]
    public void Create_invokes_the_method_group_once_per_call_with_a_fresh_id_and_current_utc()
    {
        var first = CreateAndCheck();
        var second = CreateAndCheck();

        Assert.NotEqual(first.EventId, second.EventId);

        static Opened CreateAndCheck()
        {
            int calls = 0;
            Opened? constructed = null;
            var before = DateTimeOffset.UtcNow;

            Opened Capture(Guid eventId, DateTimeOffset occurredOnUtc)
            {
                var entered = DateTimeOffset.UtcNow;
                calls++;
                AssertGeneratedPair(eventId, occurredOnUtc, before, entered);
                constructed = new Opened(eventId, occurredOnUtc);
                return constructed;
            }

            Opened result = DomainEvent.Create(factory: Capture);

            Assert.Equal(1, calls);
            Assert.Same(constructed, result);
            Assert.Null(result.CorrelationId);
            Assert.Null(result.TenantId);
            return result;
        }
    }

    [Theory]
    [InlineData("trace-17", "tenant-29")]
    [InlineData(" trace-\u03B1 ", "\u03A9-tenant\t")]
    [InlineData(" \t", "  ")]
    [InlineData(null, "tenant-29")]
    [InlineData("trace-17", null)]
    [InlineData(null, null)]
    public void Create_preserves_the_callback_reference_payload_and_scope_through_each_public_view(
        string? correlation, string? tenant)
    {
        Guid suppliedId = Guid.Empty;
        DateTimeOffset suppliedTime = default;
        AcceptanceStockCounted? constructed = null;
        int calls = 0;
        var before = DateTimeOffset.UtcNow;

        AcceptanceStockCounted result = DomainEvent.Create((id, time) =>
        {
            var entered = DateTimeOffset.UtcNow;
            calls++;
            AssertGeneratedPair(id, time, before, entered);
            suppliedId = id;
            suppliedTime = time;
            constructed = new AcceptanceStockCounted(id, time, correlation, tenant, 73);
            return constructed;
        });

        Assert.Equal(1, calls);
        Assert.Same(constructed, result);
        Assert.Equal(73, result.Count);
        var data = Assert.IsAssignableFrom<IDomainEvent>(result);
        INotification notification = data;
        Assert.Same(result, notification);
        Assert.Equal(suppliedId, data.EventId);
        AssertTimestamp(suppliedTime, data.OccurredOnUtc);
        Assert.Equal(correlation, data.CorrelationId);
        Assert.Equal(tenant, data.TenantId);

        DomainEvent asBase = result;
        var (eventId, occurredOnUtc, correlationId, tenantId) = asBase;
        Assert.Equal(suppliedId, eventId);
        AssertTimestamp(suppliedTime, occurredOnUtc);
        Assert.Equal(correlation, correlationId);
        Assert.Equal(tenant, tenantId);
    }

    [Fact]
    public void Create_leaves_an_existing_record_unchanged_when_the_callback_ignores_both_arguments()
    {
        var existing = new AcceptanceStockCounted(Guid.Empty, KnownTime, " original ", "tenant-5", -8);
        int calls = 0;
        var before = DateTimeOffset.UtcNow;

        DomainEvent result = DomainEvent.Create<DomainEvent>((id, time) =>
        {
            var entered = DateTimeOffset.UtcNow;
            calls++;
            AssertGeneratedPair(id, time, before, entered);
            return existing;
        });

        Assert.Equal(1, calls);
        Assert.Same(existing, result);
        var counted = Assert.IsType<AcceptanceStockCounted>(result);
        Assert.Equal(Guid.Empty, counted.EventId);
        AssertTimestamp(KnownTime, counted.OccurredOnUtc);
        Assert.Equal(" original ", counted.CorrelationId);
        Assert.Equal("tenant-5", counted.TenantId);
        Assert.Equal(-8, counted.Count);
    }

    [Fact]
    public void Create_rejects_a_missing_factory_synchronously_with_its_parameter_name()
    {
        // Reference array slots are null at runtime even for a non-nullable element type.
        var slots = new Func<Guid, DateTimeOffset, AcceptanceStockCounted>[1];
        var error = Assert.Throws<ArgumentNullException>(
            () => DomainEvent.Create<AcceptanceStockCounted>(factory: slots[0]));

        Assert.Equal("factory", error.ParamName);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void Create_passes_through_a_runtime_null_result_after_one_invocation()
    {
        var slots = new Opened[1];
        int calls = 0;
        var before = DateTimeOffset.UtcNow;

        Opened? result = DomainEvent.Create((id, time) =>
        {
            var entered = DateTimeOffset.UtcNow;
            calls++;
            AssertGeneratedPair(id, time, before, entered);
            return slots[0];
        });

        Assert.Equal(1, calls);
        Assert.Null(result);
    }

    [Fact]
    public void Create_propagates_the_original_callback_failure_synchronously_without_retry()
    {
        var failure = new InvalidOperationException("Entry unavailable", new FormatException("Bad entry"));
        AssertSingleFailure(failure);
    }

    [Fact]
    public void Create_propagates_cancellation_with_the_original_token_without_retry()
    {
        var token = new CancellationToken(canceled: true);
        var failure = new OperationCanceledException("Count canceled", new TimeoutException(), token);

        var observed = AssertSingleFailure(failure);

        Assert.Equal(token, observed.CancellationToken);
    }

    [Fact]
    public void Record_equality_includes_scope_and_payload_and_copies_preserve_the_original()
    {
        var original = new AcceptanceStockCounted(KnownId, KnownTime, "trace-1", "tenant-4", 18);
        var matching = new AcceptanceStockCounted(KnownId, KnownTime, "trace-1", "tenant-4", 18);
        Assert.NotSame(original, matching);
        Assert.Equal(original, matching);

        DomainEvent asBase = original;
        var changedTenant = asBase with { TenantId = "tenant-7" };
        var changedCorrelation = asBase with { CorrelationId = "trace-2" };
        var changedPayload = original with { Count = 19 };

        Assert.NotEqual(asBase, changedTenant);
        Assert.NotEqual(asBase, changedCorrelation);
        Assert.NotEqual(original, changedPayload);
        Assert.Equal(new AcceptanceStockCounted(KnownId, KnownTime, "trace-1", "tenant-7", 18), changedTenant);
        Assert.Equal(new AcceptanceStockCounted(KnownId, KnownTime, "trace-2", "tenant-4", 18), changedCorrelation);
        Assert.Equal(19, changedPayload.Count);
        Assert.Equal(matching, original);
        Assert.Equal("trace-1", original.CorrelationId);
        Assert.Equal("tenant-4", original.TenantId);
        Assert.Equal(18, original.Count);
    }

    [Fact]
    public void Concrete_json_round_trip_restores_explicit_identity_offset_scope_and_payload()
    {
        var source = new AcceptanceStockCounted(KnownId, KnownTime, " trace-\u03C0 ", "tenant-27", 412);

        string json = JsonSerializer.Serialize(source);
        var restored = JsonSerializer.Deserialize<AcceptanceStockCounted>(json);

        Assert.NotNull(restored);
        Assert.NotSame(source, restored);
        Assert.Equal(KnownId, restored.EventId);
        AssertTimestamp(KnownTime, restored.OccurredOnUtc);
        Assert.Equal(" trace-\u03C0 ", restored.CorrelationId);
        Assert.Equal("tenant-27", restored.TenantId);
        Assert.Equal(412, restored.Count);
    }

    [Fact]
    public void Public_factory_requires_a_domain_event_subtype_and_returns_that_type()
    {
        Func<Func<Guid, DateTimeOffset, AcceptanceStockCounted>, AcceptanceStockCounted> create = DomainEvent.Create<AcceptanceStockCounted>;
        var definition = create.Method.GetGenericMethodDefinition();
        var resultType = Assert.Single(definition.GetGenericArguments());

        Assert.True(definition.IsPublic);
        Assert.True(definition.IsStatic);
        Assert.True(typeof(DomainEvent).IsAbstract);
        Assert.Contains(typeof(DomainEvent), resultType.GetGenericParameterConstraints());
        Assert.Equal(resultType, definition.ReturnType);
        var parameter = Assert.Single(definition.GetParameters());
        Assert.Equal("factory", parameter.Name);
        Assert.Equal(typeof(Func<,,>).MakeGenericType(typeof(Guid), typeof(DateTimeOffset), resultType),
            parameter.ParameterType);
        Assert.Throws<ArgumentException>(() => definition.MakeGenericMethod(typeof(IDomainEvent)));
    }

    [Theory]
    [InlineData(nameof(DomainEvent.EventId), typeof(Guid))]
    [InlineData(nameof(DomainEvent.OccurredOnUtc), typeof(DateTimeOffset))]
    [InlineData(nameof(DomainEvent.CorrelationId), typeof(string))]
    [InlineData(nameof(DomainEvent.TenantId), typeof(string))]
    public void Public_event_metadata_has_typed_getters_and_init_only_record_properties(
        string name, Type propertyType)
    {
        var contract = typeof(IDomainEvent).GetProperty(name);
        var property = typeof(DomainEvent).GetProperty(name);

        Assert.NotNull(contract);
        Assert.NotNull(property);
        Assert.Equal(propertyType, contract.PropertyType);
        Assert.Equal(propertyType, property.PropertyType);
        Assert.NotNull(contract.GetGetMethod());
        Assert.NotNull(property.GetGetMethod());
        var setter = property.GetSetMethod();
        Assert.NotNull(setter);
        Assert.Contains(typeof(IsExternalInit), setter.ReturnParameter.GetRequiredCustomModifiers());
    }

    private static TException AssertSingleFailure<TException>(TException failure)
        where TException : Exception
    {
        var marker = new object();
        failure.Data["marker"] = marker;
        string message = failure.Message;
        var inner = failure.InnerException;
        int calls = 0;
        var before = DateTimeOffset.UtcNow;

        var observed = Assert.Throws<TException>(() => DomainEvent.Create<AcceptanceStockCounted>((id, time) =>
        {
            var entered = DateTimeOffset.UtcNow;
            calls++;
            AssertGeneratedPair(id, time, before, entered);
            throw failure;
        }));

        Assert.Equal(1, calls);
        Assert.Same(failure, observed);
        Assert.Equal(message, observed.Message);
        Assert.Same(inner, observed.InnerException);
        Assert.Same(marker, observed.Data["marker"]);
        return observed;
    }

    private static void AssertGeneratedPair(
        Guid id, DateTimeOffset time, DateTimeOffset before, DateTimeOffset entered)
    {
        Assert.NotEqual(Guid.Empty, id);
        Assert.InRange(time, before, entered);
        Assert.Equal(TimeSpan.Zero, time.Offset);
    }

    private static void AssertTimestamp(DateTimeOffset expected, DateTimeOffset actual)
    {
        Assert.Equal(expected, actual);
        Assert.Equal(expected.Offset, actual.Offset);
    }
}
