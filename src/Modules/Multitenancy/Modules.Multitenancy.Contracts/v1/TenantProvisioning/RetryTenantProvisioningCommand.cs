using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Contracts.v1.TenantProvisioning;

public sealed record RetryTenantProvisioningCommand(string TenantId) : ICommand<TenantProvisioningStatusDto>;