using System.Security.Claims;

namespace GhaylStack.Framework.Core.Context;

public interface ICurrentUser
{
    string? Name { get; }
    Guid GetUserId();
    string? GetUserEmail();
    string? GetTenant();
    bool IsAuthenticated();
    bool IsInRole(string role);
    IEnumerable<Claim>? GetUserClaims();
}
