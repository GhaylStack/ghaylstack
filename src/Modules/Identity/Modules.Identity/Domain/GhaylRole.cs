using Microsoft.AspNetCore.Identity;

namespace GhaylStack.Modules.Identity.Domain;

[GhaylStack.Framework.Core.StoredName("GhaylRole")]
public class GhaylRole : IdentityRole
{
    public GhaylRole(string name, string? description = null)
        : base(name)
    {
        ArgumentNullException.ThrowIfNull(name);
        NormalizedName = name.ToUpperInvariant();
        Description = description;
    }

    public string? Description { get; set; }
}
