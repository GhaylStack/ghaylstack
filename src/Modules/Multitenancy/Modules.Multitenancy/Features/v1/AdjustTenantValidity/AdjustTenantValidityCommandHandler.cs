using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.v1.AdjustTenantValidity;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Features.v1.AdjustTenantValidity;

public sealed class AdjustTenantValidityCommandHandler(ITenantService tenantService)
    : ICommandHandler<AdjustTenantValidityCommand, AdjustTenantValidityCommandResponse>
{
    public async ValueTask<AdjustTenantValidityCommandResponse> Handle(
        AdjustTenantValidityCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var effectiveDate = await tenantService.AdjustValidityAsync(
            command.TenantId, command.ValidUpto, cancellationToken).ConfigureAwait(false);

        return new AdjustTenantValidityCommandResponse(command.TenantId, effectiveDate);
    }
}
