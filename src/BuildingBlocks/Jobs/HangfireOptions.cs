using System.ComponentModel.DataAnnotations;

namespace GhaylStack.Framework.Jobs;

/// <summary>Dashboard settings whose login fields must be supplied before options validation.</summary>
public sealed class HangfireOptions
{
    [Required, MinLength(3)]
    public string UserName { get; set; } = null!;

    [Required, MinLength(12)]
    public string Password { get; set; } = null!;

    public string Route { get; set; } = "/jobs";
}
