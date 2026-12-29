using System.Text;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.RabbitMq;
using GhaylStack.Framework.Eventing.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RabbitMQ.Client;
using Xunit;

namespace Framework.Tests.Eventing;

public sealed class BrokerPublicationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LazyConnectionRecoversAndPreservesTheWireEnvelope()
    {
        var settings = Settings();
        var value = DeliveryEnvelope.Create() with { Detail = "رسالة" };
        var serializer = new JsonEventSerializer();
        var connection = Substitute.For<IConnection>();
        var channel = Substitute.For<IChannel>();
        connection.IsOpen.Returns(true);
        channel.IsOpen.Returns(true);
        connection.CreateChannelAsync(Arg.Any<CreateChannelOptions>(), Arg.Any<CancellationToken>())
            .Returns(channel);
        var opened = new TaskCompletionSource<IConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        opened.SetResult(connection);
        int connections = 0;
        ConnectionFactory? observed = null;
        var bus = new RabbitMqEventBus(serializer, Options.Create(settings), NullLogger<RabbitMqEventBus>.Instance,
            (factory, _) =>
            {
                observed = factory;
                connections++;
                return connections == 1
                    ? Task.FromException<IConnection>(new IOException("synthetic disconnect"))
                    : opened.Task;
            });

        await using var cleanup = bus.ConfigureAwait(true);
        await bus.PublishAsync(Array.Empty<IIntegrationEvent>(), Ct);
        Assert.Equal(0, connections);
        await bus.PublishAsync(value, Ct);
        Assert.Equal(2, connections);
        Assert.NotNull(observed);
        Assert.True(observed.Ssl.Enabled);
        Assert.Equal(settings.Host, observed.Ssl.ServerName);
        await channel.Received(1).ExchangeDeclareAsync(settings.ExchangeName, ExchangeType.Topic,
            durable: true, autoDelete: false, cancellationToken: Ct);
        await channel.Received(1).BasicPublishAsync(
            settings.ExchangeName, value.GetType().FullName!, false,
            Arg.Is<BasicProperties>(properties => Matches(value, properties)),
            Arg.Is<ReadOnlyMemory<byte>>(payload => Encoding.UTF8.GetString(payload.ToArray()) == serializer.Serialize(value)), Ct);
        await bus.DisposeAsync();
        await bus.DisposeAsync();
        await channel.Received(1).DisposeAsync();
        await connection.Received(1).DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => bus.PublishAsync(value, Ct));
    }

    [Fact]
    public async Task ConcurrentPublishersUseOneChannelAndDisposalWaitsForBoth()
    {
        var channel = Substitute.For<IChannel>();
        var connection = Substitute.For<IConnection>();
        channel.IsOpen.Returns(true);
        connection.IsOpen.Returns(true);
        connection.CreateChannelAsync(Arg.Any<CreateChannelOptions>(), Arg.Any<CancellationToken>()).Returns(channel);
        var opened = new TaskCompletionSource<IConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var bus = new RabbitMqEventBus(new JsonEventSerializer(), Options.Create(Settings()),
            NullLogger<RabbitMqEventBus>.Instance, (_, _) =>
            {
                Interlocked.Increment(ref calls);
                started.TrySetResult();
                return opened.Task;
            });
        await using var cleanup = bus.ConfigureAwait(true);
        var first = bus.PublishAsync(DeliveryEnvelope.Create(), Ct);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        var second = bus.PublishAsync(DeliveryEnvelope.Create(), Ct);
        var closing = bus.DisposeAsync().AsTask();
        try
        {
            Assert.Equal(1, Volatile.Read(ref calls));
            Assert.False(second.IsCompleted);
            Assert.False(closing.IsCompleted);
        }
        finally
        {
            opened.SetResult(connection);
        }

        await Task.WhenAll(first, second, closing).WaitAsync(Ct);
        Assert.Equal(1, calls);
        await channel.Received(2).BasicPublishAsync(Arg.Any<string>(), Arg.Any<string>(), false,
            Arg.Any<BasicProperties>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
        await connection.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task RetryExhaustionIsVisibleAndCancellationPreventsConnection()
    {
        int attempts = 0;
        var settings = Settings();
        var bus = new RabbitMqEventBus(new JsonEventSerializer(), Options.Create(settings),
            NullLogger<RabbitMqEventBus>.Instance, (_, _) =>
            {
                attempts++;
                return Task.FromException<IConnection>(new IOException("unreachable"));
            });
        await using var cleanup = bus.ConfigureAwait(true);
        var value = DeliveryEnvelope.Create();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bus.PublishAsync(value, new CancellationToken(true)));
        Assert.Equal(0, attempts);
        await Assert.ThrowsAsync<IOException>(() => bus.PublishAsync(value, Ct));
        Assert.Equal(settings.PublishRetryCount + 1, attempts);
    }

    [Fact]
    public async Task InvalidTopologyCannotConnect()
    {
        var settings = Settings();
        settings.QueuePrefix = string.Empty;
        int attempts = 0;
        var bus = new RabbitMqEventBus(new JsonEventSerializer(), Options.Create(settings),
            NullLogger<RabbitMqEventBus>.Instance, (_, _) =>
            {
                attempts++;
                return Task.FromException<IConnection>(new IOException("unexpected"));
            });

        await using var cleanup = bus.ConfigureAwait(true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bus.PublishAsync(DeliveryEnvelope.Create(), Ct));
        Assert.Equal(0, attempts);
    }

    private static bool Matches(DeliveryEnvelope value, BasicProperties properties) =>
        properties.ContentType == "application/json" && properties.Persistent
        && properties.MessageId == value.Id.ToString("D")
        && properties.CorrelationId == value.CorrelationId
        && properties.Timestamp.UnixTime == new DateTimeOffset(value.OccurredOnUtc).ToUnixTimeSeconds()
        && properties.Headers is not null
        && properties.Headers["event-type"] as string == value.GetType().AssemblyQualifiedName
        && properties.Headers["tenant-id"] as string == value.TenantId
        && properties.Headers["source"] as string == value.Source;

    private static RabbitMqOptions Settings() => new()
    {
        Host = "broker.invalid",
        UseSsl = true,
        UserName = "fixture",
        Password = Guid.NewGuid().ToString("N"),
        QueuePrefix = "sample",
        ExchangeName = "sample.events",
        PublishRetryCount = 2,
        PublishRetryDelayMs = 1
    };
}
