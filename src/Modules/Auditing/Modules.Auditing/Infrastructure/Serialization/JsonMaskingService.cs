using System;
using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using GhaylStack.Modules.Auditing.Contracts;

namespace GhaylStack.Modules.Auditing;

/// <summary>Conceals sensitive fields in a serialized copy of an audit payload.</summary>
public sealed class JsonMaskingService : IAuditMaskingService
{
    /// <inheritdoc />
    public MaskingResult ApplyMasking(object payload)
    {
        try
        {
            var tree = JsonSerializer.SerializeToNode(payload);
            if (tree is not null)
            {
                var count = AuditPayloadMask.Mask(tree, entityChange: false);
                if (count > 0)
                {
                    return new MaskingResult(tree, count);
                }
            }
        }
        catch (JsonException)
        {
            // The public contract preserves the input on JSON conversion failure.
        }

        return new MaskingResult(payload, 0);
    }
}

internal static class AuditPayloadMask
{
    private static readonly SearchValues<string> Fragments = SearchValues.Create(
        ["apiKey", "authCode", "authorization", "bearer", "connectionString",
         "otp", "password", "pin", "secret", "token"],
        StringComparison.OrdinalIgnoreCase);

    internal static string Serialize(IAuditSerializer serializer, AuditEnvelope envelope)
    {
        var original = serializer.SerializePayload(envelope.Payload);
        var tree = JsonNode.Parse(original);
        if (tree is null || Mask(tree, envelope.EventType == AuditEventType.EntityChange) == 0)
        {
            return original;
        }

        return tree.ToJsonString();
    }

    internal static int Mask(JsonNode? value, bool entityChange)
    {
        var count = 0;
        switch (value)
        {
            case JsonArray items:
                foreach (var item in items)
                {
                    count += Mask(item, entityChange);
                }

                break;

            case JsonObject fields:
                // Read metadata first, even when the value members precede it.
                var hideValues = entityChange && IndicatesSensitiveChange(fields);
                for (var index = 0; index < fields.Count; index++)
                {
                    var (name, child) = fields.GetAt(index);
                    if (IsSensitiveName(name) || (hideValues && IsChangeValue(name)))
                    {
                        fields.SetAt(index, "****");
                        count++;
                    }
                    else
                    {
                        count += Mask(child, entityChange);
                    }
                }

                break;
        }

        return count;
    }

    private static bool IsSensitiveName(string name) => name.AsSpan().ContainsAny(Fragments);

    private static bool IsChangeValue(string name) =>
        name.Equals("OldValue", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("NewValue", StringComparison.OrdinalIgnoreCase);

    private static bool IndicatesSensitiveChange(JsonObject fields)
    {
        foreach (var (key, node) in fields)
        {
            if (node is not JsonValue scalar)
            {
                continue;
            }

            if (key.Equals("IsSensitive", StringComparison.OrdinalIgnoreCase) &&
                scalar.TryGetValue<bool>(out var flag) && flag)
            {
                return true;
            }

            if (key.Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                scalar.TryGetValue<string>(out var name) && name is not null && IsSensitiveName(name))
            {
                return true;
            }
        }

        return false;
    }
}
