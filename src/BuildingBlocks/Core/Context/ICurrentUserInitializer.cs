using System.Security.Claims;

namespace GhaylStack.Framework.Core.Context;

public interface ICurrentUserInitializer
{
    void SetCurrentUser(ClaimsPrincipal user);
    void SetCurrentUserId(string userId);
}
