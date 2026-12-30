using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Localization;
using GhaylStack.Modules.Billing.Services;
using Mediator;
using Microsoft.Extensions.Options;
using System.Net;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.CreateTopupRequest;

public sealed class CreateTopupRequestCommandHandler(
    BillingDbContext db,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    ICurrentUser currentUser,
    IBillingService billingService,
    IOptions<BillingCurrencyOptions> currencyOptions) : ICommandHandler<CreateTopupRequestCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateTopupRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var tenantId = tenantAccessor.MultiTenantContext?.TenantInfo?.Id
            ?? throw new UnauthorizedException("Tenant context is required.").Localized("Error.TenantContextRequired");

        var wallet = await billingService.GetOrCreateWalletAsync(
            tenantId, currencyOptions.Value.DefaultCurrency, cancellationToken);
        ValidateAmount(command, wallet.Currency);

        var requester = currentUser.IsAuthenticated() ? currentUser.GetUserId().ToString() : null;
        var request = TopupRequest.Create(tenantId, command.Amount, wallet.Currency, command.Note, requester);
        db.TopupRequests.Add(request);
        await db.SaveChangesAsync(cancellationToken);
        return request.Id;
    }

    private static void ValidateAmount(CreateTopupRequestCommand command, string walletCurrency)
    {
        // Older clients sent amounts in USD even when a different wallet default was configured.
        var denomination = command.Currency ?? "USD";
        if (!string.Equals(denomination, walletCurrency, StringComparison.Ordinal))
        {
            throw new CustomException("The requested currency does not match the wallet currency.",
                errors: null, statusCode: HttpStatusCode.Conflict)
                .Localized<BillingResources>("Billing.TopupCurrencyMismatch", denomination, walletCurrency);
        }

        var digits = Money.FractionDigits(walletCurrency);
        if (decimal.Round(command.Amount, digits, MidpointRounding.AwayFromZero) != command.Amount)
        {
            throw new CustomException("The top-up amount has too many decimal places for the wallet currency.",
                errors: null, statusCode: HttpStatusCode.BadRequest)
                .Localized<BillingResources>("Billing.TopupAmountPrecision", walletCurrency, digits);
        }
    }
}
