using System.Globalization;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.TenantProvisioning;
using GhaylStack.Modules.Multitenancy.Provisioning;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Features.v1.TenantProvisioning.GetTenantProvisioningStatus;

public sealed class GetTenantProvisioningStatusQueryHandler(ITenantProvisioningService provisioningService)
    : IQueryHandler<GetTenantProvisioningStatusQuery, TenantProvisioningStatusDto>
{
    public async ValueTask<TenantProvisioningStatusDto> Handle(
        GetTenantProvisioningStatusQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentException.ThrowIfNullOrWhiteSpace(query.TenantId);
        cancellationToken.ThrowIfCancellationRequested();

        var status = await provisioningService.GetStatusAsync(query.TenantId, cancellationToken).ConfigureAwait(false);
        if (status is null || !string.Equals(status.TenantId, query.TenantId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
                ? "تعذّر التحقق من حالة تجهيز المستأجر المطلوب."
                : "The requested tenant's provisioning status could not be verified.");
        }

        if (string.IsNullOrEmpty(status.Error) && status.Steps.All(step => string.IsNullOrEmpty(step.Error)))
        {
            return status;
        }

        // An earlier failed attempt may still have diagnostics even if a later attempt succeeded.
        var notice = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
            ? "حدث خطأ أثناء تجهيز المستأجر."
            : "An error occurred during tenant provisioning.";
        return status with
        {
            Error = string.IsNullOrEmpty(status.Error) ? status.Error : notice,
            Steps = status.Steps.Select(step => string.IsNullOrEmpty(step.Error)
                ? step
                : step with { Error = notice }).ToArray()
        };
    }
}
