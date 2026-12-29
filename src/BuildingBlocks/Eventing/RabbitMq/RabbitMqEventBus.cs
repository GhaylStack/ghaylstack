using System.Text;
using GhaylStack.Framework.Eventing.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace GhaylStack.Framework.Eventing.RabbitMq;

public sealed partial class RabbitMqEventBus : IEventBus, IAsyncDisposable
{
    private readonly IEventSerializer _serializer;
    private readonly RabbitMqOptions _settings;
    private readonly ILogger<RabbitMqEventBus> _logger;
    private readonly Func<ConnectionFactory, CancellationToken, Task<IConnection>> _connect;
    private readonly SemaphoreSlim _channelGate = new(1, 1);
    private readonly Lock _lifecycle = new();
    private IConnection? _connection;
    private IChannel? _channel;
    private Task? _shutdown;

    public RabbitMqEventBus(
        IEventSerializer serializer, IOptions<RabbitMqOptions> options, ILogger<RabbitMqEventBus> logger)
        : this(serializer, options, logger, static (factory, ct) => factory.CreateConnectionAsync(ct))
    {
    }

    internal RabbitMqEventBus(
        IEventSerializer serializer, IOptions<RabbitMqOptions> options, ILogger<RabbitMqEventBus> logger,
        Func<ConnectionFactory, CancellationToken, Task<IConnection>> connect)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _settings = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _connect = connect;
    }

    public async Task PublishAsync(IEnumerable<IIntegrationEvent> events, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        ct.ThrowIfCancellationRequested();
        foreach (var item in events)
        {
            await PublishAsync(item, ct).ConfigureAwait(false);
        }
    }

    public async Task PublishAsync(IIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ct.ThrowIfCancellationRequested();
        if (!_settings.IsConfigured())
        {
            throw new InvalidOperationException(RabbitMqOptions.ConfigurationError);
        }

        var payload = Encoding.UTF8.GetBytes(_serializer.Serialize(@event));
        var routingKey = @event.GetType().FullName!;
        int attempt = 0;
        while (true)
        {
            await EnterChannelAsync(ct).ConfigureAwait(false);
            try
            {
                var channel = await OpenChannelAsync(ct).ConfigureAwait(false);
                await channel.BasicPublishAsync(
                    _settings.ExchangeName, routingKey, mandatory: false, PropertiesFor(@event), payload, ct)
                    .ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                await ResetAsync().ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (attempt >= _settings.PublishRetryCount)
                {
                    PublishExhausted(_logger, @event.Id);
                    throw;
                }

                attempt++;
                PublishRetry(_logger, @event.Id, attempt);
            }
            finally
            {
                _channelGate.Release();
            }

            await Task.Delay(_settings.PublishRetryDelayMs, ct).ConfigureAwait(false);
        }
    }

    private static BasicProperties PropertiesFor(IIntegrationEvent value) => new()
    {
        ContentType = "application/json",
        Persistent = true,
        MessageId = value.Id.ToString("D"),
        Timestamp = new AmqpTimestamp(new DateTimeOffset(DateTime.SpecifyKind(value.OccurredOnUtc, DateTimeKind.Utc)).ToUnixTimeSeconds()),
        CorrelationId = value.CorrelationId,
        Headers = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["event-type"] = value.GetType().AssemblyQualifiedName,
            ["tenant-id"] = value.TenantId ?? string.Empty,
            ["source"] = value.Source
        }
    };

    private Task EnterChannelAsync(CancellationToken ct)
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_shutdown is not null, this);
            return _channelGate.WaitAsync(ct);
        }
    }

    private async Task<IChannel> OpenChannelAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
        {
            return _channel;
        }

        await ResetAsync().ConfigureAwait(false);
        var factory = new ConnectionFactory
        {
            HostName = _settings.Host,
            Port = _settings.Port,
            UserName = _settings.UserName,
            Password = _settings.Password,
            VirtualHost = _settings.VirtualHost,
            Ssl = new SslOption { Enabled = _settings.UseSsl, ServerName = _settings.Host },
            // Exactly one owner controls reconnection and exchange declaration.
            AutomaticRecoveryEnabled = false
        };
        _connection = await _connect(factory, ct).ConfigureAwait(false);
        var confirmations = new CreateChannelOptions(
            publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        _channel = await _connection.CreateChannelAsync(confirmations, ct).ConfigureAwait(false);
        await _channel.ExchangeDeclareAsync(_settings.ExchangeName, ExchangeType.Topic, durable: true,
            autoDelete: false, cancellationToken: ct).ConfigureAwait(false);
        return _channel;
    }

    private async Task ResetAsync()
    {
        var channel = _channel;
        var connection = _connection;
        _channel = null;
        _connection = null;
        await ReleaseAsync(channel).ConfigureAwait(false);
        await ReleaseAsync(connection).ConfigureAwait(false);
    }

    private async Task ReleaseAsync(IAsyncDisposable? resource)
    {
        if (resource is null)
        {
            return;
        }

        try
        {
            await resource.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Closing a disconnected channel can fail. Preserve the original publish failure.
            CloseFailed(_logger);
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_lifecycle)
        {
            _shutdown ??= ShutdownAsync();
            return new ValueTask(_shutdown);
        }
    }

    private async Task ShutdownAsync()
    {
        // Admission and shutdown are ordered by _lifecycle. All publishers already
        // waiting for the channel are ahead of this waiter and no new ones can enter.
        await _channelGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await ResetAsync().ConfigureAwait(false);
        }
        finally
        {
            _channelGate.Dispose();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retrying event {Id} on a fresh broker channel. Retry {Attempt}.")]
    private static partial void PublishRetry(ILogger logger, Guid id, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Broker publication exhausted retries for event {Id}.")]
    private static partial void PublishExhausted(ILogger logger, Guid id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A disconnected broker resource could not be closed cleanly.")]
    private static partial void CloseFailed(ILogger logger);
}
