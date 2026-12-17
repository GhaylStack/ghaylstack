using Microsoft.AspNetCore.Identity;

namespace GhaylStack.Modules.Identity.Domain;

[GhaylStack.Framework.Core.StoredName("FshRole")]
public class GhaylRole : IdentityRole
{
    public string? Description { get; set; }

    public GhaylRole(string name, string? description = null)
        : base(name)
    {
        ArgumentNullException.ThrowIfNull(name);

        Description = description;
        NormalizedName = name.ToUpperInvariant();
    }
}