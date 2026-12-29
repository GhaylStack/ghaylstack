using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using GhaylStack.Modules.Files.Services;

namespace GhaylStack.Modules.Files.IntegrationEventHandlers;

/// <summary>Retry a committed visibility move without allowing a message to select an arbitrary object.</summary>
public sealed class DeleteSupersededObjectHandler(FileStorageRelocator relocator)
    : IIntegrationEventHandler<FileStorageKeyChangedIntegrationEvent>
{
    public Task HandleAsync(FileStorageKeyChangedIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ct.ThrowIfCancellationRequested();
        var tenant = @event.TenantId;
        var id = @event.FileAssetId;
        if (string.IsNullOrWhiteSpace(tenant) || @event.OldStorageKey == @event.NewStorageKey ||
            !FileCleanupKeys.TryAsset(@event.OldStorageKey, tenant, id, @event.OwnerType, out var before) ||
            !FileCleanupKeys.TryAsset(@event.NewStorageKey, tenant, id, @event.OwnerType, out var after) ||
            before != after || !FileCleanupKeys.UnderRoot(@event.NewStorageKey, @event.Visibility))
        {
            return Task.CompletedTask;
        }

        // The relocator rechecks the ambient tenant and current/restorable references under
        // the asset lock. A reversal can make the old object live again before any retry.
        return relocator.DeleteIfUnreferencedAsync(id, @event.OldStorageKey, ct);
    }
}
