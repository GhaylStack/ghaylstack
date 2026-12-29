using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;

namespace GhaylStack.Modules.Files.Services.Scanning;

internal sealed class ClamAvConnectionSettings
{
    private const string ComposeService = "scanner";
    private readonly IPAddress? _literal;
    private readonly int _port;
    private int _inFlight;
    private readonly int _maxConcurrent;

    private ClamAvConnectionSettings(IPAddress? literal, int port, int maxBytes, int seconds, int maxConcurrent)
    {
        _literal = literal;
        _port = port;
        MaxBytes = maxBytes;
        Timeout = TimeSpan.FromSeconds(seconds);
        _maxConcurrent = maxConcurrent;
    }

    public int MaxBytes { get; }
    public TimeSpan Timeout { get; }

    public static ClamAvConnectionSettings? Parse(IConfiguration section)
    {
        var host = section["Host"];
        IPAddress? address = null;
        if (host != ComposeService &&
            (!IPAddress.TryParse(host, out address) ||
             !address.ToString().Equals(host, StringComparison.OrdinalIgnoreCase) ||
             !IsPrivate(address)))
        {
            return null;
        }

        var port = ReadNumber(section["Port"], 3310);
        var bytes = ReadNumber(section["MaxBytes"], 50 * 1024 * 1024);
        var seconds = ReadNumber(section["TimeoutSeconds"], 30);
        var concurrency = ReadNumber(section["MaxConcurrentScans"], 4);
        if (port is < 1 or > 65535 || bytes is < 1 or > 1_073_741_824 ||
            seconds is < 1 or > 300 || concurrency is < 1 or > 32)
        {
            return null;
        }

        return new ClamAvConnectionSettings(address, port, bytes, seconds, concurrency);
    }

    // Avoid queuing more uploads behind an unavailable daemon while holding file row locks.
    public bool TryEnter()
    {
        if (Interlocked.Increment(ref _inFlight) <= _maxConcurrent) return true;
        Exit();
        return false;
    }

    public void Exit() => Interlocked.Decrement(ref _inFlight);

    public async ValueTask<IPEndPoint> ResolveAsync(CancellationToken token)
    {
        if (_literal is not null) return new IPEndPoint(_literal, _port);

        // Resolve the single trusted service alias once. Validate the entire answer before
        // connecting to a numeric address. Never pass a hostname to the socket.
        var answers = await Dns.GetHostAddressesAsync(ComposeService, token);
        return SelectPrivateEndpoint(answers, _port);
    }

    internal static IPEndPoint SelectPrivateEndpoint(IReadOnlyList<IPAddress> answers, int port)
    {
        if (answers.Count == 0 || !answers.All(IsPrivate))
        {
            throw new InvalidOperationException("Scanner endpoint is unavailable.");
        }

        return new IPEndPoint(answers[0], port);
    }

    private static int ReadNumber(string? value, int defaultValue)
    {
        if (value is null)
        {
            return defaultValue;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
    }

    private static bool IsPrivate(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] is 10 or 127 ||
                   (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168);
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 &&
               address.ScopeId == 0 &&
               (address.Equals(IPAddress.IPv6Loopback) || (bytes[0] & 0xfe) == 0xfc);
    }
}
