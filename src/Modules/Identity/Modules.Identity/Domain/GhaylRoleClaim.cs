using Microsoft.AspNetCore.Identity;

namespace GhaylStack.Modules.Identity.Domain;

[GhaylStack.Framework.Core.StoredName("GhaylRoleClaim")]
public class GhaylRoleClaim : IdentityRoleClaim<string>
{
    public string? CreatedBy { get; init; }
    public DateTimeOffset CreatedOn { get; init; }
}