using System.Globalization;
using System.Security.Claims;

namespace GhaylStack.Framework.Shared.Identity.Claims;

public static class ClaimsPrincipalExtensions
{
    public static string? GetEmail(this ClaimsPrincipal principal) =>
        Value(principal, ClaimTypes.Email);

    public static string? GetTenant(this ClaimsPrincipal principal) =>
        Value(principal, "tenant");

    public static string? GetFullName(this ClaimsPrincipal principal) =>
        Value(principal, "fullName");

    public static string? GetFirstName(this ClaimsPrincipal principal) =>
        Value(principal, ClaimTypes.Name);

    public static string? GetSurname(this ClaimsPrincipal principal) =>
        Value(principal, ClaimTypes.Surname);

    public static string? GetPhoneNumber(this ClaimsPrincipal principal) =>
        Value(principal, ClaimTypes.MobilePhone);

    public static string? GetUserId(this ClaimsPrincipal principal) =>
        Value(principal, ClaimTypes.NameIdentifier);

    public static Uri? GetImageUrl(this ClaimsPrincipal principal) =>
        Uri.TryCreate(Value(principal, "image_url"), UriKind.Absolute, out var image) ? image : null;

    public static DateTimeOffset GetExpiration(this ClaimsPrincipal principal)
    {
        string seconds = Value(principal, "exp") ?? throw new InvalidOperationException("Missing exp claim.");
        return DateTimeOffset.FromUnixTimeSeconds(long.Parse(seconds, CultureInfo.InvariantCulture));
    }

    private static string? Value(ClaimsPrincipal principal, string claimType)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.FindFirst(claimType)?.Value;
    }
}
