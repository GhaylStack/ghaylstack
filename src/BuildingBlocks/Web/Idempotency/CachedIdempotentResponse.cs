namespace GhaylStack.Framework.Web.Idempotency;

public sealed record CachedIdempotentResponse
{
    public int StatusCode { get; init; }
    public string? ContentType { get; init; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1819", Justification = "The persisted response contract uses a byte array, encoded as base64 in JSON.")]
    [System.Text.Json.Serialization.JsonRequired]
    public byte[] Body { get; init; } = [];

    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
}
