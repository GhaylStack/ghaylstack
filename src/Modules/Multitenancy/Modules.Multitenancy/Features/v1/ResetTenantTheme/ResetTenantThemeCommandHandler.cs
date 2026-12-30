using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ResetTenantTheme;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Features.v1.ResetTenantTheme;

public sealed class ResetTenantThemeCommandHandler(
    ITenantThemeService themeService,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : ICommandHandler<ResetTenantThemeCommand>
{
    public async ValueTask<Unit> Handle(ResetTenantThemeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var tenantId = tenantAccessor.MultiTenantContext?.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            throw new InvalidOperationException(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
                ? "يلزم تحديد المستأجر الحالي لإعادة ضبط المظهر."
                : "A current tenant is required to reset the theme.");
        }

        await themeService.ResetThemeAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
