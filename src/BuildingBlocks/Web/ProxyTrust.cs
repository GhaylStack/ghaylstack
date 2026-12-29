using GhaylStack.Framework.Web.TrustedProxy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace GhaylStack.Framework.Web;

internal static class ProxyTrust
{
    public static void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<TrustedProxyOptions>(configuration.GetSection(nameof(TrustedProxyOptions)));

        // Run after host configuration. Automatic forwarding can empty both trust lists.
        services.AddOptions<ForwardedHeadersOptions>()
            .PostConfigure<IOptions<TrustedProxyOptions>>(static (headers, trust) => Apply(headers, trust.Value));
    }

    private static void Apply(ForwardedHeadersOptions headers, TrustedProxyOptions trust)
    {
        if (trust.ForwardLimit < 1)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"TrustedProxyOptions:ForwardLimit is {trust.ForwardLimit}. A positive hop count is required."));
        }

        headers.ForwardLimit = trust.ForwardLimit;
        headers.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        headers.KnownProxies.Clear();
        headers.KnownIPNetworks.Clear();

        var proxies = trust.KnownProxies ?? [];
        var networks = trust.KnownNetworks ?? [];
        if (proxies.Length == 0 && networks.Length == 0)
        {
            var loopback = new ForwardedHeadersOptions();
            foreach (var address in loopback.KnownProxies)
            {
                headers.KnownProxies.Add(address);
            }

            foreach (var network in loopback.KnownIPNetworks)
            {
                headers.KnownIPNetworks.Add(network);
            }

            return;
        }

        foreach (var value in proxies)
        {
            if (!TryReadAddress(value, out var address))
            {
                throw new InvalidOperationException($"TrustedProxyOptions:KnownProxies contains an invalid IP address '{value}'.");
            }

            headers.KnownProxies.Add(address);
        }

        foreach (var value in networks)
        {
            var separator = value?.IndexOf('/', StringComparison.Ordinal) ?? -1;
            if (separator < 1 || !TryReadAddress(value.AsSpan(0, separator), out _) ||
                !System.Net.IPNetwork.TryParse(value, out var network))
            {
                throw new InvalidOperationException($"TrustedProxyOptions:KnownNetworks contains an invalid CIDR '{value}'.");
            }

            headers.KnownIPNetworks.Add(network);
        }
    }

    // IPAddress accepts integers and octal shorthand. Require four decimal octets for trust settings.
    private static bool TryReadAddress(ReadOnlySpan<char> text, [NotNullWhen(true)] out IPAddress? address) =>
        IPAddress.TryParse(text, out address) &&
        (address.AddressFamily != AddressFamily.InterNetwork || text.SequenceEqual(address.ToString()));
}
