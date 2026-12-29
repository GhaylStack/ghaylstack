using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GhaylStack.Modules.Auditing.Contracts;

public sealed class NumericEnumConverter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
{
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return (TEnum)Enum.ToObject(typeof(TEnum), reader.GetInt64());
            case JsonTokenType.String:
                var value = reader.GetString();
                return string.IsNullOrWhiteSpace(value) ? default : Enum.Parse<TEnum>(value, ignoreCase: true);
            default:
                throw new JsonException($"Unexpected token {reader.TokenType} when reading {typeof(TEnum).Name}.");
        }
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
    }
}
