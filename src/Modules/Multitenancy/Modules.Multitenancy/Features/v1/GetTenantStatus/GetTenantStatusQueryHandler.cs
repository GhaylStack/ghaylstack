using System.Globalization;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantStatus;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenantStatus;

public sealed class GetTenantStatusQueryHandler(ITenantService tenantService)
    : IQueryHandler<GetTenantStatusQuery, TenantStatusDto>
{
    public async ValueTask<TenantStatusDto> Handle(GetTenantStatusQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentException.ThrowIfNullOrWhiteSpace(query.TenantId);
        cancellationToken.ThrowIfCancellationRequested();

        var status = await tenantService.GetStatusAsync(query.TenantId, cancellationToken).ConfigureAwait(false);
        if (status is null || !string.Equals(status.Id, query.TenantId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
                ? "تعذّر التحقق من حالة المستأجر المطلوب."
                : "The requested tenant's status could not be verified.");
        }

        return status;
    }
}
