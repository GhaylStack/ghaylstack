using System.Buffers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Modules.Auditing.Contracts;

namespace GhaylStack.Modules.Auditing;

public sealed class SystemTextJsonAuditSerializer : IAuditSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ProtectMembers } }
    };

    public string SerializePayload(object payload)
    {
        // Build a detached view so protecting dictionaries and JSON input never
        // changes the object used by the caller or by another audit consumer.
        var snapshot = JsonSerializer.SerializeToNode(payload, Options);
        if (snapshot is null)
        {
            return "null";
        }

        if (IsCredential(snapshot))
        {
            return JsonSerializer.Serialize(AuditValueProtection.Mask, Options);
        }

        ProtectContents(snapshot);
        return snapshot.ToJsonString(Options);
    }

    private static void ProtectMembers(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        for (var index = type.Properties.Count - 1; index >= 0; index--)
        {
            var property = type.Properties[index];
            var member = property.AttributeProvider as MemberInfo;
            // Inspect field-targeted annotations without reading a backing field's value.
            var field = member is PropertyInfo info
                ? info.DeclaringType?.GetTypeInfo().GetDeclaredField($"<{info.Name}>k__BackingField")
                : null;

            if (AuditValueProtection.Ignored(member, field))
            {
                type.Properties.RemoveAt(index);
            }
            else if (property.Get is { } read && AuditValueProtection.Sensitive(property.Name, member, field))
            {
                // A replacement string works for protected members of any CLR type.
                var replacement = type.CreateJsonPropertyInfo(typeof(string), property.Name);
                replacement.Order = property.Order;
                replacement.Get = instance => read(instance) is null ? null : AuditValueProtection.Mask;
                type.Properties[index] = replacement;
            }
        }
    }

    private static void ProtectContents(JsonNode node)
    {
        switch (node)
        {
            case JsonObject fields:
                ProtectFields(fields);
                break;
            case JsonArray values:
                for (var index = 0; index < values.Count; index++)
                {
                    if (values[index] is { } child)
                    {
                        ProtectChild(child, false);
                    }
                }

                break;
        }
    }

    private static void ProtectFields(JsonObject fields)
    {
        // Dictionary and JSON keys retain their input casing. Inspect the entire
        // change before writing either side, even if the marker comes last.
        var protectedChange = fields.Any(static pair => IsProtectionMarker(pair.Key, pair.Value));

        for (var index = 0; index < fields.Count; index++)
        {
            var (key, value) = fields.GetAt(index);
            if (value is null)
            {
                continue;
            }

            var changeValue = protectedChange && (key.Equals("oldValue", StringComparison.OrdinalIgnoreCase)
                || key.Equals("newValue", StringComparison.OrdinalIgnoreCase));
            ProtectChild(value, changeValue || AuditValueProtection.SensitiveName(key));
        }
    }

    private static bool IsProtectionMarker(string key, JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return false;
        }

        if (key.Equals("isSensitive", StringComparison.OrdinalIgnoreCase))
        {
            return value.TryGetValue<bool>(out var marked) && marked;
        }

        return key.Equals("name", StringComparison.OrdinalIgnoreCase) &&
            value.TryGetValue<string>(out var name) && AuditValueProtection.SensitiveName(name);
    }

    private static bool IsCredential(JsonNode node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && AuditValueProtection.ContainsCredential(text);

    private static void ProtectChild(JsonNode child, bool mask)
    {
        if (mask || IsCredential(child))
        {
            child.ReplaceWith(AuditValueProtection.Mask);
        }
        else
        {
            ProtectContents(child);
        }
    }
}

/// <summary>Common rules for audit snapshots and relational property changes.</summary>
internal static class AuditValueProtection
{
    internal const string Mask = "****";

    private static readonly SearchValues<string> ProtectedNames = SearchValues.Create(
    [
        "password", "passcode", "secret", "token", "apikey", "connectionstring", "securitystamp",
        "authorization", "cookie", "credential", "privatekey", "recoverycode", "signedurl",
        "signedlink", "presigned", "resetlink", "magiclink", "invitelink", "querystring",
        "onetimecode", "recoveryphrase", "stacktrace", "usercontent", "privatecontent"
    ], StringComparison.OrdinalIgnoreCase);

    internal static bool Ignored(MemberInfo? member, FieldInfo? field) =>
        Marked<AuditIgnoreAttribute>(member) || Marked<AuditIgnoreAttribute>(field);

    internal static bool Sensitive(string wireName, MemberInfo? member, FieldInfo? field) =>
        Marked<AuditSensitiveAttribute>(member) || Marked<AuditSensitiveAttribute>(field) ||
        SensitiveName(wireName) || (member is not null && SensitiveName(member.Name));

    private static bool Marked<T>(MemberInfo? member) where T : Attribute =>
        member?.IsDefined(typeof(T), inherit: true) == true;

    internal static bool SensitiveName(string name)
    {
        var normalized = name.Replace("_", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal)
            .Replace(".", "", StringComparison.Ordinal);
        return normalized.AsSpan().ContainsAny(ProtectedNames);
    }

    internal static bool ContainsCredential(object? value) => value is string text &&
        (text.AsSpan().TrimStart().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
         text.AsSpan().TrimStart().StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("token=", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("signature=", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("password=", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("sig=", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("code=", StringComparison.OrdinalIgnoreCase) ||
         (text.Contains('?', StringComparison.Ordinal) &&
            (text.StartsWith('/', StringComparison.Ordinal) || text.Contains("://", StringComparison.Ordinal))));
}
