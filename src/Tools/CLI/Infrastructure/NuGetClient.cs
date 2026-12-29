using System.Text.Json;

namespace GhaylStack.CLI.Infrastructure;

internal static class NuGetClient
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };

    internal static async Task<string?> LatestAsync(string packageId, CancellationToken cancellationToken)
    {
        string slug = packageId switch
        {
            GhaylConstants.Tool => "ghaylstack.cli",
            GhaylConstants.Template => "ghaylstack.net.starterkit",
            _ => throw new ArgumentOutOfRangeException(nameof(packageId)),
        };
        var address = new Uri($"https://api.nuget.org/v3-flatcontainer/{slug}/index.json");
        try
        {
            string json = await Client.GetStringAsync(address, cancellationToken).ConfigureAwait(false);
            return SelectVersion(json);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException ||
            (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    internal static string? SelectVersion(string json)
    {
        using var index = JsonDocument.Parse(json);
        if (index.RootElement.ValueKind != JsonValueKind.Object ||
            !index.RootElement.TryGetProperty("versions", out var versions) ||
            versions.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? stable = null;
        string? last = null;
        foreach (var entry in versions.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(entry.GetString()))
            {
                last = entry.GetString();
                if (last is not null && !last.Split('+', 2)[0].Contains('-', StringComparison.Ordinal))
                {
                    stable = last;
                }
            }
        }

        return stable ?? last;
    }
}
