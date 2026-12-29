using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using NSubstitute;

namespace Identity.Tests.Handlers;

internal static class GrantConfirmation
{
    internal static void ReturnCreated(IImpersonationGrantService grants,
        Func<ImpersonationGrantDto, ImpersonationGrantDto>? transform = null)
    {
        grants.CreateAsync(Arg.Any<CreateGrantInput>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var input = call.Arg<CreateGrantInput>();
            var created = new ImpersonationGrantDto(Guid.NewGuid(), input.Jti,
                input.ActorUserId, input.ActorUserName, input.ActorTenantId,
                input.ImpersonatedUserId, input.ImpersonatedUserName, input.ImpersonatedTenantId,
                input.Reason, input.StartedAtUtc, input.ExpiresAtUtc,
                null, null, null, null, null, ImpersonationGrantStatus.Active);
            return Task.FromResult(transform is null ? created : transform(created));
        });
    }
}
