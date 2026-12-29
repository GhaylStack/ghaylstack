using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Mappings;
using GhaylStack.Modules.Billing.Services;
using Mediator;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.GetMyWallet;

public sealed class GetMyWalletQueryHandler(
    IBillingService billingService,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    IOptions<BillingCurrencyOptions> currencyOptions)
    : IQueryHandler<GetMyWalletQuery, WalletDto>
{
    public async ValueTask<WalletDto> Handle(GetMyWalletQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var tenantId = BillingAccess.RequireTenant(tenantAccessor);
        var wallet = await billingService
            .GetOrCreateWalletAsync(tenantId, currencyOptions.Value.DefaultCurrency, cancellationToken)
            .ConfigureAwait(false);

        BillingAccess.EnsureOwner(tenantId, wallet.TenantId);
        return wallet.ToDto();
    }
}
