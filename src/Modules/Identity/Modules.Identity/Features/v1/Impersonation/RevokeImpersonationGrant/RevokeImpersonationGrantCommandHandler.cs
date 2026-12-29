using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.RevokeImpersonationGrant;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.RevokeImpersonationGrant;

public sealed class RevokeImpersonationGrantCommandHandler(
    IImpersonationGrantService grantService,
    ICurrentUser currentUser,
    ISecurityAudit securityAudit,
    IRequestContext requestContext,
    ILogger<RevokeImpersonationGrantCommandHandler> logger)
    : ICommandHandler<RevokeImpersonationGrantCommand, ImpersonationGrantDto>
{
    private static readonly Action<ILogger, Exception?> ReportCompletion = LoggerMessage.Define(
        LogLevel.Warning, new EventId(6102, "ImpersonationRevocationCompleted"),
        "Impersonation grant revocation request completed.");

    public async ValueTask<ImpersonationGrantDto> Handle(
        RevokeImpersonationGrantCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated())
        {
            throw new UnauthorizedException();
        }

        var home = currentUser.GetTenant();
        if (string.IsNullOrWhiteSpace(home))
        {
            throw new UnauthorizedException("Missing tenant context.").Localized("Error.InvalidTenant");
        }

        Guid caller;
        try
        {
            caller = currentUser.GetUserId();
        }
        catch (FormatException)
        {
            throw new UnauthorizedException();
        }

        if (caller == Guid.Empty)
        {
            throw new UnauthorizedException();
        }

        var grant = await grantService.GetByIdAsync(request.GrantId, cancellationToken).ConfigureAwait(false);
        if (grant is null || grant.Id != request.GrantId ||
            (home != MultitenancyConstants.Root.Id &&
             home != grant.ActorTenantId &&
             home != grant.ImpersonatedTenantId))
        {
            throw new NotFoundException("Impersonation grant not found.")
                .Localized<IdentityResources>("Identity.ImpersonationGrantNotFound");
        }

        if (request.Reason is { Length: > 500 })
        {
            throw new CustomException("Error.BadRequest", errors: null, statusCode: HttpStatusCode.BadRequest)
                .Localized("Validation.ReasonMaxLength");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = await grantService.RevokeAsync(
            grant.Id, caller.ToString("D"), currentUser.Name, request.Reason, cancellationToken).ConfigureAwait(false);

        // Record the original parties in the protected audit even on an idempotent repeat.
        await securityAudit.ImpersonationEndedAsync(
            grant.ActorUserId, grant.ActorTenantId, grant.ImpersonatedUserId, grant.ImpersonatedTenantId,
            requestContext.ClientId ?? "unknown", cancellationToken).ConfigureAwait(false);

        ReportCompletion(logger, null);
        return result;
    }
}
