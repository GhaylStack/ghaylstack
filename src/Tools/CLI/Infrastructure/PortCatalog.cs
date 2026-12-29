using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;

namespace GhaylStack.CLI.Infrastructure;

internal static class PortCatalog
{
    internal static string InspectionHint => "Could not inspect TCP listeners. Check " +
        (OperatingSystem.IsWindows() ? "Get-NetTCPConnection -State Listen" :
        UnixHint) + ".";

    private static string UnixHint =>
        OperatingSystem.IsMacOS() ? "lsof -nP -iTCP -sTCP:LISTEN" : "ss -ltnp";

    internal static async Task<Dictionary<int, string>?> ReadAsync(
        HashSet<int> requested, CancellationToken cancellationToken)
    {
        var conflicts = new Dictionary<int, string>();
        if (requested.Count == 0)
        {
            return conflicts;
        }

        // The platform API identifies listeners independently of tool availability,
        // process visibility, and localized state names in netstat output.
        try
        {
            var active = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            foreach (var endpoint in active.Where(e => requested.Contains(e.Port)))
            {
                conflicts[endpoint.Port] = string.Empty;
            }
        }
        catch (Exception e) when (e is Win32Exception or PlatformNotSupportedException or
            UnauthorizedAccessException or IOException)
        {
            return null;
        }

        if (conflicts.Count != 0)
        {
            await AnnotateAsync(conflicts, cancellationToken).ConfigureAwait(false);
        }

        return conflicts;
    }

    private static async Task AnnotateAsync(Dictionary<int, string> conflicts, CancellationToken cancellationToken)
    {
        ProcessResult owners;
        if (OperatingSystem.IsWindows())
        {
            owners = await ProcessRunner.QueryAsync("netstat", ["-ano"], cancellationToken).ConfigureAwait(false);
        }
        else if (OperatingSystem.IsMacOS())
        {
            owners = await ProcessRunner.QueryAsync("lsof", ["-nP", "-iTCP", "-sTCP:LISTEN"], cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            owners = await ProcessRunner.QueryAsync("ss", ["-H", "-ltnp"], cancellationToken).ConfigureAwait(false);
        }

        foreach (string row in owners.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var (endpoint, owner) = ParseRow(row);
            if (endpoint is null || owner is null)
            {
                continue;
            }

            string value = endpoint[(endpoint.LastIndexOf(':', StringComparison.Ordinal) + 1)..];
            if (int.TryParse(value, CultureInfo.InvariantCulture, out int port) && conflicts.ContainsKey(port) &&
                int.TryParse(owner, CultureInfo.InvariantCulture, out int pid) && pid > 0)
            {
                conflicts[port] = Owner(pid);
            }
        }
    }

    private static (string? Endpoint, string? Pid) ParseRow(string row)
    {
        string[] fields = row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (OperatingSystem.IsWindows())
        {
            return fields.Length == 5 && fields[0] == "TCP" && fields[2].EndsWith(":0", StringComparison.Ordinal)
                ? (fields[1], fields[4]) : default;
        }

        if (OperatingSystem.IsMacOS())
        {
            return fields.Length >= 4 && fields[^1] == "(LISTEN)" ? (fields[^2], fields[1]) : default;
        }

        int start = row.IndexOf("pid=", StringComparison.Ordinal);
        if (fields.Length < 5 || start < 0)
        {
            return default;
        }

        int end = row.IndexOfAny([',', ')'], start + 4);
        return (fields[3], row[(start + 4)..(end < 0 ? row.Length : end)]);
    }

    private static string Owner(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return $" by {process.ProcessName} (PID {pid})";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException or
            NotSupportedException)
        {
            return $" by PID {pid}";
        }
    }
}
