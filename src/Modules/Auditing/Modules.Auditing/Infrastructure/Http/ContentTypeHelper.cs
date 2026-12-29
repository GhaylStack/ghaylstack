using Microsoft.Net.Http.Headers;

namespace GhaylStack.Modules.Auditing;

internal static class ContentTypeHelper
{
    public static bool IsJsonLike(string? contentType, ISet<string> allowed)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        if (MediaTypeHeaderValue.TryParse(contentType, out var parsed))
        {
            return allowed.Contains(parsed.MediaType.ToString());
        }

        var boundary = contentType.IndexOf(';', StringComparison.Ordinal);
        return allowed.Contains((boundary < 0 ? contentType : contentType[..boundary]).Trim());
    }
}
