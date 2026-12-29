using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal sealed record FileGrant(FileGrantSubject Subject, string Key, string Revision, bool Inline)
{
    // The protected ticket carries a compact binding to the committed metadata, not the original filename.
    internal static string Version(FileAsset asset) => Convert.ToBase64String(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            asset.Id, asset.StorageKey, asset.OwnerType, asset.OwnerId, asset.CreatedByUserId,
            asset.Visibility, asset.FileName, asset.OriginalFileName, asset.SizeBytes, asset.ContentType,
            Created = asset.CreatedAtUtc.Ticks, Updated = asset.UpdatedAtUtc?.Ticks
        })));

    public override string ToString() => nameof(FileGrant);
}

internal sealed class FileGrantCodec(IDataProtectionProvider? provider, ManagedFileDeliveryOptions options, TimeProvider clock)
{
    private const string Route = "/_ghayl/file";
    private const string QueryPrefix = "?grant=";
    private const int MaxTokenLength = 3072;

    // Use only the host's key ring and application discriminator, including on secondary nodes.
    private readonly ITimeLimitedDataProtector? _protector = provider?
        .CreateProtector("GhaylStack.Modules.Files.Download", "v1").ToTimeLimitedDataProtector();

    internal static bool ValidOrigin(string? origin, bool development)
    {
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Host.Length == 0 || origin.EndsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        var authority = uri.GetLeftPart(UriPartial.Authority);
        var configured = origin.TrimEnd('/');
        if (!configured.Equals(authority, StringComparison.OrdinalIgnoreCase) &&
            !(uri.IsDefaultPort && configured.Equals(authority + ":" + uri.Port.ToString(
                System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps ||
            (development && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback &&
                (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    (IPAddress.TryParse(uri.Host, out var address) && IPAddress.IsLoopback(address))));
    }

    internal PresignedDownloadResponse? Issue(FileGrant grant)
    {
        if (_protector is null || grant.Subject.ExpiresAt <= clock.GetUtcNow())
        {
            return null;
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(grant);
        var token = WebEncoders.Base64UrlEncode(_protector.Protect(payload, grant.Subject.ExpiresAt));
        if (token.Length > MaxTokenLength)
        {
            return null;
        }

        var root = options.Origin?.TrimEnd('/');
        var link = new Uri(root + Route + QueryPrefix + token,
            string.IsNullOrEmpty(root) ? UriKind.Relative : UriKind.Absolute);
        return new PresignedDownloadResponse(link, grant.Subject.ExpiresAt);
    }

    internal static bool IsRoute(HttpRequest request) => request.Path.StartsWithSegments(Route, StringComparison.OrdinalIgnoreCase);

    internal FileGrant? Redeem(HttpRequest request)
    {
        var query = request.QueryString.Value;
        var feature = request.HttpContext.Features.Get<IHttpRequestFeature>();
        var original = feature?.RawTarget;
        // Suppress the capability before invoking any dependent service or response observer.
        request.QueryString = QueryString.Empty;
        if (feature is not null)
        {
            feature.RawTarget = Route;
        }

        if (_protector is null || request.PathBase.HasValue || request.Path.Value != Route ||
            query is null || !query.StartsWith(QueryPrefix, StringComparison.Ordinal) ||
            query.Length > QueryPrefix.Length + MaxTokenLength ||
            (!string.IsNullOrEmpty(original) && original != Route + query))
        {
            return null;
        }

        var token = query[QueryPrefix.Length..];
        if (token.Length == 0 || !token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return null;
        }

        try
        {
            var envelope = WebEncoders.Base64UrlDecode(token);
            if (WebEncoders.Base64UrlEncode(envelope) != token)
            {
                return null;
            }

            var data = _protector.Unprotect(envelope, out var expires);
            var grant = JsonSerializer.Deserialize<FileGrant>(data);
            return grant?.Subject?.ExpiresAt == expires && expires > clock.GetUtcNow() ? grant : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
