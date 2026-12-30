using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GhaylStack.Modules.Auditing.Contracts;

/// <summary>Writes integer masks and accepts legacy enum text on input.</summary>
public sealed class NumericEnumConverter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
{
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            // Quoted integers must fit the enum's underlying type.
            var text = reader.GetString();
            return string.IsNullOrWhiteSpace(text) ? default : Enum.Parse<TEnum>(text, ignoreCase: true);
        }

        if (reader.TokenType != JsonTokenType.Number)
        {
            throw new JsonException($"Unexpected token {reader.TokenType} when reading {typeof(TEnum).Name}.");
        }

        // Numeric masks retain their low bits, including flags unknown to this version.
        long mask = reader.GetInt64();
        return (TEnum)Enum.ToObject(typeof(TEnum), mask);
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        long mask = Convert.ToInt64(value, CultureInfo.InvariantCulture);
        writer.WriteNumberValue(mask);
    }
}
