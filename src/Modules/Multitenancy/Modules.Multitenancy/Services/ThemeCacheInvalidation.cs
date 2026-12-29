using Microsoft.Extensions.Caching.Hybrid;

namespace GhaylStack.Modules.Multitenancy.Services;

internal static class ThemeCacheInvalidation
{
    public static async Task ApplyAsync(HybridCache cache, IEnumerable<(string Key, string Tag)> entries,
        string defaultKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var pending = new List<Task>();
        foreach (var (key, tag) in entries)
        {
            pending.Add(RemoveKeyAsync(key));
            pending.Add(RemoveTagAsync(tag));
        }

        pending.Add(RemoveKeyAsync(defaultKey));

        // An async wrapper also captures exceptions thrown before a cache
        // provider returns a ValueTask. Every independent removal gets a turn.
        var completion = Task.WhenAll(pending);
        try
        {
            await completion.ConfigureAwait(false);
        }
        catch when (completion.Exception is { InnerExceptions.Count: > 1 } failures)
        {
            throw failures;
        }

        async Task RemoveKeyAsync(string key)
            => await cache.RemoveAsync(key, ct).ConfigureAwait(false);

        async Task RemoveTagAsync(string tag)
            => await cache.RemoveByTagAsync(tag, ct).ConfigureAwait(false);
    }
}
