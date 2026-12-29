using System.Net;
using System.Net.Sockets;

namespace GhaylStack.Modules.Webhooks.Services;

public static class WebhookUrlGuard
{
    private static readonly IPNetwork[] NonPublicV4 =
    [
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"),
        IPNetwork.Parse("192.0.2.0/24"),
        IPNetwork.Parse("192.88.99.0/24"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("198.18.0.0/15"),
        IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"),
        IPNetwork.Parse("224.0.0.0/3")
    ];

    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");
    private static readonly IPNetwork[] NonPublicV6 =
    [
        IPNetwork.Parse("2001::/23"),       // Special-purpose and transition networks
        IPNetwork.Parse("2001:db8::/32"),   // Documentation
        IPNetwork.Parse("2002::/16"),       // 6to4
        IPNetwork.Parse("3fff::/20")        // Documentation
    ];

    public static bool IsBlockedHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        var name = host.Trim().TrimEnd('.');
        if (IPAddress.TryParse(name, out var literal))
        {
            return IsBlockedAddress(literal);
        }

        return Uri.CheckHostName(name) != UriHostNameType.Dns
            || name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || name.Equals("localhost.localdomain", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBlockedAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return ip.AddressFamily switch
        {
            AddressFamily.InterNetwork => NonPublicV4.Any(network => network.Contains(ip)),
            AddressFamily.InterNetworkV6 => !GlobalV6.Contains(ip) || ip.ScopeId != 0
                || NonPublicV6.Any(network => network.Contains(ip)),
            _ => true
        };
    }

    internal static bool IsHttpTarget(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var target)
        && (target.Scheme == Uri.UriSchemeHttps || target.Scheme == Uri.UriSchemeHttp)
        && target.Port > 0 && target.UserInfo.Length == 0;

    internal static bool IsAllowedDestination(string url)
    {
        try
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var target) && !IsBlockedHost(target.IdnHost);
        }
        catch (UriFormatException)
        {
            // An unrepresentable internationalized host cannot be resolved safely.
            return false;
        }
    }

    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ct.ThrowIfCancellationRequested();
        var destination = context.DnsEndPoint;
        if (IsBlockedHost(destination.Host))
        {
            throw new HttpRequestException("Webhook destination is unavailable.");
        }

        var addresses = await ResolveAsync(destination.Host, ct).ConfigureAwait(false);
        foreach (var ip in addresses)
        {
            ct.ThrowIfCancellationRequested();
            if (!IsBlockedAddress(ip))
            {
                var stream = await TryConnectAsync(ip, destination.Port, ct).ConfigureAwait(false);
                if (stream is not null)
                {
                    return stream;
                }
            }
        }

        ct.ThrowIfCancellationRequested();
        throw new HttpRequestException("No eligible webhook connection succeeded.");
    }

    private static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        try
        {
            return await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            ct.ThrowIfCancellationRequested();
            throw new HttpRequestException("Webhook destination resolution failed.");
        }
    }

    private static async ValueTask<NetworkStream?> TryConnectAsync(IPAddress address, int port, CancellationToken ct)
    {
        Socket? socket = null;
        try
        {
            // Connect to this verified IP directly. The original host is retained by HttpClient for TLS.
            socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(new IPEndPoint(address, port), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var stream = new NetworkStream(socket, ownsSocket: true);
            socket = null;
            return stream;
        }
        catch (SocketException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
        finally
        {
            socket?.Dispose();
        }
    }
}
