using System.Text.Json;
using System.Text.Json.Nodes;
using GhaylStack.Modules.Auditing.Contracts;

namespace GhaylStack.Modules.Auditing;

public sealed class JsonMaskingService : IAuditMaskingService
{
    public MaskingResult ApplyMasking(object payload)
    {
        try
        {
            var copy = JsonSerializer.SerializeToNode(payload);
            var replaced = AuditPayloadMask.Mask(copy, entityChange: false);
            return replaced == 0 ? new(payload, 0) : new(copy!, replaced);
        }
        catch (JsonException)
        {
            // The public result preserves the original. Sinks must inspect the serialized form independently.
            return new(payload, 0);
        }
    }
}

internal static class AuditPayloadMask
{
    private static readonly string[] Keywords =
    [
        "password", "secret", "token", "otp", "pin", "accessToken", "refreshToken",
        "apiKey", "clientSecret", "authCode", "authorization", "bearer", "connectionString"
    ];

    internal static string Serialize(IAuditSerializer serializer, AuditEnvelope envelope)
    {
        // Use the configured serializer exactly once. Only its parsed, validated output may be stored.
        var text = serializer.SerializePayload(envelope.Payload);
        var document = JsonNode.Parse(text);
        return Mask(document, envelope.EventType == AuditEventType.EntityChange) == 0
            ? text
            : document!.ToJsonString();
    }

    internal static int Mask(JsonNode? value, bool entityChange)
    {
        var count = 0;
        if (value is JsonArray items)
        {
            foreach (var child in items)
            {
                count += Mask(child, entityChange);
            }
        }
        else if (value is JsonObject fields)
        {
            var sensitiveChange = entityChange && DescribesSensitiveChange(fields);
            for (var index = 0; index < fields.Count; index++)
            {
                var (name, child) = fields.GetAt(index);
                if (IsSensitive(name) || (sensitiveChange && IsChangeValue(name)))
                {
                    fields[name] = "****";
                    count++;
                }
                else
                {
                    count += Mask(child, entityChange);
                }
            }
        }

        return count;
    }

    private static bool IsSensitive(string name) =>
        Keywords.Any(keyword => name.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    private static bool IsChangeValue(string name) =>
        name.Equals(nameof(PropertyChange.OldValue), StringComparison.OrdinalIgnoreCase)
        || name.Equals(nameof(PropertyChange.NewValue), StringComparison.OrdinalIgnoreCase);

    private static bool DescribesSensitiveChange(JsonObject fields)
    {
        foreach (var (name, value) in fields)
        {
            if (name.Equals(nameof(PropertyChange.IsSensitive), StringComparison.OrdinalIgnoreCase)
                && value?.GetValueKind() == JsonValueKind.True)
            {
                return true;
            }

            if (name.Equals(nameof(PropertyChange.Name), StringComparison.OrdinalIgnoreCase)
                && value is JsonValue scalar && scalar.TryGetValue<string>(out var property)
                && IsSensitive(property))
            {
                return true;
            }
        }

        return false;
    }
}
