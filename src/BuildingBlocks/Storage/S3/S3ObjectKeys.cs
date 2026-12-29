using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Storage.S3;

/// <summary>Maps trusted public references and logical keys into one bucket namespace.</summary>
internal sealed class S3ObjectKeys
{
    private readonly string _prefix;
    private readonly string? _publicBase;
    private readonly string? _transportBase;
    private readonly string _awsBase;
    private readonly bool _hasGateway;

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
        _hasGateway = _publicBase is not null && IsGateway(new Uri(_publicBase), options.PresignEndpoint);
        PublicRead = options.PublicRead;
    }

    internal string Bucket { get; }
    private bool PublicRead { get; }

    private static string? CleanBase(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().TrimEnd('/');

    private bool IsGateway(Uri gateway, string? signer)
    {
        var host = gateway.IdnHost.TrimEnd('.');
        // Neither AWS path-style / virtual-host endpoints nor a custom object's alternate
        // bucket hostname should become a fallback for revocable file delivery.
        if ((host.EndsWith(".amazonaws.com", StringComparison.OrdinalIgnoreCase) ||
             host.EndsWith(".amazonaws.com.cn", StringComparison.OrdinalIgnoreCase)) &&
            host.Split('.').Any(label => label.StartsWith("s3", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return !IsOrigin(_transportBase) && !IsOrigin(signer);

        bool IsOrigin(string? address)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                return false;
            }

            var origin = new Uri(address);
            var endpoint = origin.IdnHost.TrimEnd('.');
            return gateway.Port == origin.Port &&
                (host.Equals(endpoint, StringComparison.OrdinalIgnoreCase) ||
                 host.Equals($"{Bucket}.{endpoint}", StringComparison.OrdinalIgnoreCase));
        }
    }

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
        if (_prefix.Length != 0 && relative.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        StoragePath.RequireTenant(relative, tenantId);
        if (IsStagingRoot(relative) &&
            (value != relative || tenantId is null || !ManagedUploadKeys.IsProtectedStaging(relative, tenantId)))
        {
            return null;
        }

        return _prefix.Length == 0 ? relative : prefix + relative;
    }

    private string LogicalKey(string resolvedKey) =>
        _prefix.Length == 0 ? resolvedKey : resolvedKey[(_prefix.Length + 1)..];

    private static bool IsStagingRoot(string logicalKey) =>
        logicalKey.StartsWith("staging/", StringComparison.OrdinalIgnoreCase) ||
        logicalKey.Equals("staging", StringComparison.OrdinalIgnoreCase);

    internal bool IsStaging(string resolvedKey) => IsStagingRoot(LogicalKey(resolvedKey));

    // Classify the resolved target so a prefix, trusted absolute URL or escape cannot hide it.
    internal bool IsManaged(string resolvedKey)
    {
        var logical = LogicalKey(resolvedKey);
        return IsStagingRoot(logical) || logical.Split('/').Contains("tenants", StringComparer.OrdinalIgnoreCase);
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

    internal string PublicReference(string resolvedKey, string? tenantId = null)
    {
        if (IsManaged(resolvedKey))
        {
            var logical = LogicalKey(resolvedKey);
            if (!_hasGateway || tenantId is null || !logical.StartsWith("public/", StringComparison.Ordinal) ||
                !ManagedUploadKeys.IsFinal(logical, tenantId))
            {
                throw new InvalidOperationException("Managed files require a separate authorized public gateway.");
            }
        }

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
