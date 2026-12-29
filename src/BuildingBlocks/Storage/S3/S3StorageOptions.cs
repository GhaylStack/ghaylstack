namespace GhaylStack.Framework.Storage.S3;

public sealed class S3StorageOptions
{
    public string? Bucket { get; set; }
    public string? Region { get; set; }
    public string? Prefix { get; set; }
    public string? PublicBaseUrl { get; set; }
    public string? ServiceUrl { get; set; }
    public string? PresignServiceUrl { get; set; }
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
    public bool PublicRead { get; set; } = true;
    public bool ForcePathStyle { get; set; }

    internal string? PresignEndpoint =>
        string.IsNullOrWhiteSpace(PresignServiceUrl) ? ServiceUrl?.Trim() : PresignServiceUrl.Trim();

    internal static bool ValidOrigin(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return true;
        }

        var address = setting.Trim();
        var start = address.IndexOf("://", StringComparison.Ordinal);
        if (start < 0 || !Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            !StoragePath.TryParse(address, out _, out var origin, image: true) || origin is null ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
        {
            return false;
        }

        var authority = address.AsSpan(start + 3);
        var slash = authority.IndexOf('/');
        return slash < 0 || slash == authority.Length - 1;
    }

    internal static bool ValidBase(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return true;
        }

        return StoragePath.TryParse(setting.Trim().TrimEnd('/'), out _, out var uri, image: true) &&
            uri is not null && uri.Query.Length == 0 && uri.Fragment.Length == 0;
    }

    internal static bool ValidPrefix(string? setting)
    {
        var prefix = NormalizePrefix(setting);
        if (prefix.Length == 0)
        {
            return true;
        }

        if (!StoragePath.TryParse(prefix, out var key, out var uri) || uri is not null || key != prefix)
        {
            return false;
        }

        // A physical namespace must never shadow a logical Files root.
        var first = key.Split('/', 2)[0].Trim();
        return !first.Equals("public", StringComparison.OrdinalIgnoreCase) &&
            !first.Equals("private", StringComparison.OrdinalIgnoreCase) &&
            !first.Equals("staging", StringComparison.OrdinalIgnoreCase) &&
            !first.Equals("tenants", StringComparison.OrdinalIgnoreCase);
    }

    internal static string NormalizePrefix(string? setting) => setting?.Trim().Trim('/').Trim() ?? string.Empty;
}
