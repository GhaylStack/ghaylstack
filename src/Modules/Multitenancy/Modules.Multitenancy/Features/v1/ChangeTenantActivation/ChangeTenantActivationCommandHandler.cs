using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ChangeTenantActivation;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Features.v1.ChangeTenantActivation;

public sealed class ChangeTenantActivationCommandHandler(ITenantService tenantService)
    : ICommandHandler<ChangeTenantActivationCommand, TenantLifecycleResultDto>
{
    public async ValueTask<TenantLifecycleResultDto> Handle(
        ChangeTenantActivationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var tenantId = command.TenantId;
        var transition = command.IsActive
            ? tenantService.ActivateAsync(tenantId, cancellationToken)
            : tenantService.DeactivateAsync(tenantId, cancellationToken);
        var message = await transition.ConfigureAwait(false);
        var status = await tenantService.GetStatusAsync(tenantId, cancellationToken).ConfigureAwait(false);

        return new TenantLifecycleResultDto
        {
            TenantId = status.Id,
            ValidUpto = status.ValidUpto,
            IsActive = status.IsActive,
            Message = message
        };
    }
}
