using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Serialization;
using Shouldly;
using Xunit;

namespace Framework.Tests.Eventing;

public sealed class JsonEventSerializerTests
{
    private readonly JsonEventSerializer _codec = new();

    internal sealed record SampleIntegrationEvent : IIntegrationEvent
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public DateTime OccurredOnUtc { get; init; } = DateTime.UtcNow;
        public string? TenantId { get; init; }
        public string CorrelationId { get; init; } = string.Empty;
        public string Source { get; init; } = string.Empty;
        public string Payload { get; init; } = string.Empty;
    }

    [Fact]
    public void SerializeThenDeserialize_Should_RoundTrip_When_TypeResolvable()
    {
        var sent = new SampleIntegrationEvent
        {
            TenantId = "tenant-1",
            CorrelationId = "corr-1",
            Source = "tests",
            Payload = "hello"
        };
        var json = _codec.Serialize(sent);
        var result = _codec.Deserialize(json, sent.GetType().AssemblyQualifiedName!);

        result.ShouldNotBeNull();
        var received = result.ShouldBeOfType<SampleIntegrationEvent>();
        received.Id.ShouldBe(sent.Id);
        received.TenantId.ShouldBe("tenant-1");
        received.CorrelationId.ShouldBe("corr-1");
        received.Payload.ShouldBe("hello");
    }

    [Fact]
    public void Serialize_Should_UseCamelCase_When_Serializing()
    {
        var json = _codec.Serialize(MinimalEvent());

        json.ShouldContain("\"correlationId\"");
        json.ShouldContain("\"occurredOnUtc\"");
        json.ShouldNotContain("\"CorrelationId\"", Case.Sensitive);
    }

    [Fact]
    public void Deserialize_Should_ReturnNull_When_TypeNameUnresolvable()
    {
        var json = _codec.Serialize(MinimalEvent());

        _codec.Deserialize(json, "Some.Unknown.Type, Nonexistent.Assembly").ShouldBeNull();
    }

    [Fact]
    public void Serialize_Should_Throw_When_EventNull()
    {
        Should.Throw<ArgumentNullException>(() => _codec.Serialize(null!));
    }

    [Fact]
    public void Deserialize_Should_Throw_When_PayloadOrTypeNameNull()
    {
        Should.Throw<ArgumentNullException>(() => _codec.Deserialize(null!, "x"));
        Should.Throw<ArgumentNullException>(() => _codec.Deserialize("{}", null!));
    }

    private static SampleIntegrationEvent MinimalEvent() => new() { CorrelationId = "c", Source = "s" };
}
