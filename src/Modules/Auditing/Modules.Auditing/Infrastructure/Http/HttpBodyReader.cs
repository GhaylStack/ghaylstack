using System.Buffers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Modules.Auditing;

internal static class HttpBodyReader
{
    private const int ChunkSize = 8192;

    public static Task<(object? preview, int size)> ReadRequestAsync(HttpContext ctx, int maxBytes, CancellationToken ct) =>
        ReadRequestCoreAsync(ctx, maxBytes, allowText: true, ct);

    public static async Task<(object? preview, int size)> ReadResponseAsync(Stream source, int maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();
        var position = source.CanSeek ? source.Position : 0;
        try
        {
            if (source.CanSeek)
            {
                source.Position = 0;
            }

            return await ReadAsync(source, maxBytes, allowText: true, ct).ConfigureAwait(false);
        }
        finally
        {
            if (source.CanSeek)
            {
                source.Position = position;
            }
        }
    }

    internal static async Task<(object? preview, int size)> ReadRequestCoreAsync(
        HttpContext ctx, int maxBytes, bool allowText, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();
        var request = ctx.Request;
        if (request.ContentLength == 0 || request.Body == Stream.Null || maxBytes <= 0)
        {
            return default;
        }

        request.EnableBuffering();
        var body = request.Body;
        body.Position = 0;
        try
        {
            return await ReadAsync(body, maxBytes, allowText, ct).ConfigureAwait(false);
        }
        finally
        {
            body.Position = 0;
        }
    }

    // Probe one extra byte to distinguish a complete document from a syntactically valid prefix.
    internal static int Capacity(int limit) => limit <= 0 ? 0 : (int)Math.Min((long)limit + 1, int.MaxValue);

    private static async Task<(object? preview, int size)> ReadAsync(
        Stream stream, int limit, bool allowText, CancellationToken ct)
    {
        int remaining = Capacity(limit);
        if (remaining == 0)
        {
            return default;
        }

        using var captured = new MemoryStream(Math.Min(ChunkSize, remaining));
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Min(ChunkSize, remaining));
        try
        {
            while (remaining > 0)
            {
                int count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), ct).ConfigureAwait(false);
                if (count == 0)
                {
                    break;
                }

                await captured.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                remaining -= count;
            }

            return Decode(captured, limit, allowText);
        }
        finally
        {
            captured.GetBuffer().AsSpan().Clear();
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    internal static (object? preview, int size) Decode(MemoryStream captured, int limit, bool allowText)
    {
        int size = checked((int)captured.Length);
        if (size == 0 || limit <= 0)
        {
            return default;
        }

        var contents = captured.GetBuffer().AsMemory(0, Math.Min(size, limit));
        if (size <= limit)
        {
            try
            {
                using var document = JsonDocument.Parse(contents, new JsonDocumentOptions { AllowDuplicateProperties = false });
                return (ConvertValue(document.RootElement), size);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or DecoderFallbackException)
            {
                // A malformed or ambiguous object must not be offered to a structural masker.
            }
        }

        if (!allowText)
        {
            return (null, size);
        }

        // Compatibility for direct readers only. The HTTP publisher always disables raw fallback.
        string snippet = Encoding.UTF8.GetString(contents.Span);
        if (snippet.Length > 2000)
        {
            int end = char.IsHighSurrogate(snippet[1999]) ? 1999 : 2000;
            snippet = string.Concat(snippet.AsSpan(0, end), ".(truncated)");
        }

        return (new Dictionary<string, object?>(StringComparer.Ordinal) { ["text"] = snippet }, size);
    }

    private static object? ConvertValue(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                return element.EnumerateObject().ToDictionary(
                    property => property.Name, property => ConvertValue(property.Value), StringComparer.Ordinal);
            case JsonValueKind.Array:
                return element.EnumerateArray().Select(ConvertValue).ToList();
            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.Number when element.TryGetInt64(out long integer):
                return integer;
            case JsonValueKind.Number when element.TryGetDouble(out double number) && double.IsFinite(number):
                return number;
            case JsonValueKind.Number:
                throw new JsonException("Number is outside the supported range.");
            case JsonValueKind.True:
            case JsonValueKind.False:
                return element.GetBoolean();
            default:
                return null;
        }
    }
}
