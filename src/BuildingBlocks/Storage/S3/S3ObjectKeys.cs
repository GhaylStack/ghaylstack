using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Storage.S3;

/// <summary>Maps trusted public references and logical keys into one bucket namespace.</summary>
internal sealed class S3ObjectKeys
{
    private readonly string _prefix;
    private readonly string? _publicBase;
    private readonly string? _transportBase;
    private readonly string _awsBase;

    internal S3ObjectKeys(S3StorageOptions options)
    {
        var bucket = options.Bucket?.Trim();
        if (string.IsNullOrEmpty(bucket) ||
            bucket.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '.' or '_')) ||
            bucket is "." or "..")
        {
            throw new InvalidOperationException("Storage:S3:Bucket must name an object bucket.");
        }

        Bucket = bucket;
        Validate(S3StorageOptions.ValidPrefix(options.Prefix), nameof(options.Prefix));
        Validate(S3StorageOptions.ValidBase(options.PublicBaseUrl), nameof(options.PublicBaseUrl));
        Validate(S3StorageOptions.ValidOrigin(options.ServiceUrl), nameof(options.ServiceUrl));
        Validate(S3StorageOptions.ValidOrigin(options.PresignServiceUrl), nameof(options.PresignServiceUrl));
        var region = options.Region?.Trim();
        Validate(region is null || region.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-'), nameof(options.Region));
        _prefix = S3StorageOptions.NormalizePrefix(options.Prefix);
        _publicBase = CleanBase(options.PublicBaseUrl);
        _transportBase = CleanBase(options.ServiceUrl) is { } endpoint ? $"{endpoint}/{Bucket}" : null;
        _awsBase = string.IsNullOrEmpty(region) || region.Equals("us-east-1", StringComparison.OrdinalIgnoreCase)
            ? $"https://{Bucket}.s3.amazonaws.com"
            : $"https://{Bucket}.s3.{region}.amazonaws.com";
        PublicRead = options.PublicRead;
    }

    internal string Bucket { get; }
    private bool PublicRead { get; }

    private static string? CleanBase(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().TrimEnd('/');

    private static void Validate(bool valid, string property)
    {
        if (!valid)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(S3StorageOptions),
                [$"Storage:S3:{property} is invalid."]);
        }
    }

    internal string? Resolve(string? value, string? tenantId)
    {
        if (!StoragePath.TryParse(value, out var key, out var origin))
        {
            return null;
        }

        if (origin is not null)
        {
            // The same host can serve a public base and a more specific bucket path.
            var published = StripBase(origin, key, _publicBase);
            var transport = StripBase(origin, key, _transportBase ?? _awsBase);
            var candidate = published is not null && (transport is null || published.Length < transport.Length)
                ? published : transport;
            if (string.IsNullOrEmpty(candidate))
            {
                return null;
            }

            key = candidate;
        }

        var prefix = _prefix + "/";
        var relative = _prefix.Length != 0 && key.StartsWith(prefix, StringComparison.Ordinal)
            ? key[prefix.Length..] : key;
        StoragePath.RequireTenant(relative, tenantId);
        return _prefix.Length == 0 ? relative : prefix + relative;
    }

    private static string? StripBase(Uri address, string key, string? baseUrl)
    {
        if (baseUrl is null)
        {
            return null;
        }

        var root = new Uri(baseUrl);
        if (Uri.Compare(address, root, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped,
            StringComparison.OrdinalIgnoreCase) != 0)
        {
            return null;
        }

        var path = Uri.UnescapeDataString(root.AbsolutePath.Trim('/'));
        if (path.Length == 0)
        {
            return key;
        }

        return key.StartsWith(path + "/", StringComparison.Ordinal) ? key[(path.Length + 1)..] : null;
    }

    internal string PublicReference(string resolvedKey)
    {
        var root = _publicBase ?? _transportBase ?? (PublicRead ? _awsBase : null);
        if (root is null)
        {
            return resolvedKey;
        }

        var key = resolvedKey;
        if (_publicBase is not null && _prefix.Length > 0 &&
            Uri.UnescapeDataString(new Uri(_publicBase).AbsolutePath).EndsWith("/" + _prefix, StringComparison.Ordinal))
        {
            key = key[(_prefix.Length + 1)..];
        }

        return root + StoragePath.RootedUrl(key);
    }
}
