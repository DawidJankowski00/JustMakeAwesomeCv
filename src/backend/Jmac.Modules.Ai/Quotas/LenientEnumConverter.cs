using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jmac.Modules.Ai.Quotas;

/// <summary>
/// Reads enums from model output by name, ignoring case; a value outside the enum becomes null (or the
/// default) instead of failing the whole answer. Writes the name, like <see cref="JsonStringEnumConverter"/>.
/// </summary>
internal sealed class LenientEnumConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsEnum || Nullable.GetUnderlyingType(typeToConvert)?.IsEnum == true;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var enumType = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;
        var converter = typeToConvert == enumType
            ? typeof(EnumConverter<>).MakeGenericType(enumType)
            : typeof(NullableEnumConverter<>).MakeGenericType(enumType);
        return (JsonConverter)Activator.CreateInstance(converter)!;
    }

    private static T? ReadValue<T>(ref Utf8JsonReader reader)
        where T : struct, Enum
    {
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
        {
            // A converter must read the whole value: an object or array in place of the enum is passed over.
            reader.Skip();
            return null;
        }

        return reader.TokenType == JsonTokenType.String && Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var value) && Enum.IsDefined(value)
            ? value
            : null;
    }

    private sealed class EnumConverter<T> : JsonConverter<T>
        where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ReadValue<T>(ref reader) ?? default;

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }

    private sealed class NullableEnumConverter<T> : JsonConverter<T?>
        where T : struct, Enum
    {
        public override bool HandleNull => true;

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ReadValue<T>(ref reader);

        public override void Write(Utf8JsonWriter writer, T? value, JsonSerializerOptions options)
        {
            if (value is { } some)
            {
                writer.WriteStringValue(some.ToString());
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }
}
