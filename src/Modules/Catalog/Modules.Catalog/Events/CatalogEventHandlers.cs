using GhaylStack.Modules.Catalog.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Catalog.Events;

/// <summary>Traces deliveries in the current dispatch scope without applying product changes.</summary>
public sealed class CatalogEventHandlers :
    INotificationHandler<ProductCreatedDomainEvent>,
    INotificationHandler<ProductPriceChangedDomainEvent>,
    INotificationHandler<ProductStockAdjustedDomainEvent>
{
    private static readonly Action<ILogger, string, Guid, Exception?> LogDelivery =
        LoggerMessage.Define<string, Guid>(
            LogLevel.Information,
            new EventId(1, nameof(CatalogEventHandlers)),
            "Received {EventKind} for product {ProductId}");

    private readonly ILogger<CatalogEventHandlers> _logger;

    public CatalogEventHandlers(ILogger<CatalogEventHandlers> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public ValueTask Handle(ProductCreatedDomainEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return Observe(nameof(ProductCreatedDomainEvent), notification.ProductId, cancellationToken);
    }

    public ValueTask Handle(ProductPriceChangedDomainEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return Observe(nameof(ProductPriceChangedDomainEvent), notification.ProductId, cancellationToken);
    }

    public ValueTask Handle(ProductStockAdjustedDomainEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return Observe(nameof(ProductStockAdjustedDomainEvent), notification.ProductId, cancellationToken);
    }

    private ValueTask Observe(string eventKind, Guid productId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogDelivery(_logger, eventKind, productId, null);
        return ValueTask.CompletedTask;
    }
}
