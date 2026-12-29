using System.Globalization;
using GhaylStack.Framework.Shared.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Storage.Local;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812",
    Justification = "The options factory instantiates this settings type.")]
internal sealed class LocalUploadSettings
{
    internal bool Enabled { get; private set; }
    internal string? Origin { get; private set; }
    internal bool Valid => !Enabled || Origin is not null;

    internal void Configure(IConfiguration? configuration, IServiceProvider services)
    {
        var section = configuration?.GetSection("Files:PublicDelivery");
        Enabled = section?.GetValue<bool>("EnableLocalUploadHttp") == true;
        if (Enabled && services.GetRequiredService<IWebHostEnvironment>().IsDevelopment())
        {
            Origin = ParseOrigin(section?["Origin"]);
        }
    }

    private static string? ParseOrigin(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Host.Length == 0 || uri.Port <= 0 || value.EndsWith("//", StringComparison.Ordinal) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            return null;
        }

        var canonical = uri.GetLeftPart(UriPartial.Authority);
        var configured = value.TrimEnd('/');
        return configured.Equals(canonical, StringComparison.OrdinalIgnoreCase) ||
            (uri.IsDefaultPort && configured.Equals(canonical + ":" + uri.Port.ToString(
                CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase))
            ? canonical : null;
    }
}

internal sealed record LocalUploadGrant(string Root, string Tenant, string Key, string ContentType, long Maximum,
    DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(LocalUploadGrant);
}

internal sealed class LocalUploadEndpoint(IOptions<LocalUploadSettings> options)
{
    internal const string Route = "/_ghayl/upload";
    internal const string Query = "?grant=";
    private readonly LocalGrants<LocalUploadGrant> _grants = new();
    private readonly string? _origin = options.Value.Origin;
    internal bool Enabled => _origin is not null;

    internal PresignedUploadUrl Issue(string root, string tenant, string key, string type, long maximum, TimeSpan ttl)
    {
        if (!Enabled || ttl <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("A valid local upload endpoint and lifetime are required.");
        }

        var expires = DateTimeOffset.UtcNow.Add(ttl);
        var grant = new LocalUploadGrant(root, tenant, key, type, maximum, expires);
        var token = _grants.Issue(grant, expires);
        return new PresignedUploadUrl(new Uri(_origin + Route + Query + token, UriKind.Absolute),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = type }, expires);
    }

    internal LocalUploadGrant? Consume(string query) =>
        Enabled && query.Length == Query.Length + 64 && query.StartsWith(Query, StringComparison.Ordinal)
            ? _grants.Read(query[Query.Length..], consume: true) : null;
}
