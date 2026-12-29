using System.Security.Claims;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Identity.Claims;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Localization;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class CurrentUserService : ICurrentUserService
{
    // A background operation can have an actor ID without a signed-in principal.
    // Neither initialization should prevent the other.
    private ClaimsPrincipal? _principal;
    private string? _fallbackId;

    public string? Name => _principal?.Identity?.Name;

    public Guid GetUserId()
    {
        string? value = IsAuthenticated() ? _principal!.GetUserId() : _fallbackId;
        return value is null ? Guid.Empty : Guid.Parse(value);
    }

    public string? GetUserEmail() => IsAuthenticated() ? _principal!.GetEmail() : string.Empty;

    public string? GetTenant() => IsAuthenticated() ? _principal!.GetTenant() : string.Empty;

    public bool IsAuthenticated() => _principal?.Identity?.IsAuthenticated is true;

    public bool IsInRole(string role) => IsAuthenticated() && _principal!.IsInRole(role);

    public IEnumerable<Claim>? GetUserClaims() => _principal?.Claims;

    public void SetCurrentUser(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (Interlocked.CompareExchange(ref _principal, user, null) is not null)
        {
            throw AlreadyInitialized();
        }
    }

    public void SetCurrentUserId(string userId)
    {
        if (_fallbackId is not null)
        {
            throw AlreadyInitialized();
        }

        if (!string.IsNullOrEmpty(userId) && Guid.Parse(userId) != Guid.Empty
            && Interlocked.CompareExchange(ref _fallbackId, userId, null) is not null)
        {
            throw AlreadyInitialized();
        }
    }

    private static CustomException AlreadyInitialized() =>
        new CustomException("Identity.InScopeInitializationOnly")
            .Localized<IdentityResources>("Identity.InScopeInitializationOnly");
}
