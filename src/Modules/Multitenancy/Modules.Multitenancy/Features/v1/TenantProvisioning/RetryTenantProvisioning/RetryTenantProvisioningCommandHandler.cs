using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.TenantProvisioning;
using GhaylStack.Modules.Multitenancy.Provisioning;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Features.v1.TenantProvisioning.RetryTenantProvisioning;

public sealed class RetryTenantProvisioningCommandHandler(ITenantProvisioningService provisioningService)
    : ICommandHandler<RetryTenantProvisioningCommand, TenantProvisioningStatusDto>
{
    public async ValueTask<TenantProvisioningStatusDto> Handle(
        RetryTenantProvisioningCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var tenantId = command.TenantId;
        var correlation = await provisioningService.RetryAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var status = await provisioningService.GetStatusAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(tenantId, status.TenantId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Multitenancy.InvalidProvisioningRun");
        }

        // The read model may still refer to the previous attempt.
        return status with { CorrelationId = correlation };
    }
}
