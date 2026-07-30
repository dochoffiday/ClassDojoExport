using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClassDojoExport.ClassDojo.Models;

/// <summary>
/// ClassDojo doesn't consistently send numeric fields like width/height as JSON numbers
/// (observed both numeric and string-encoded values across attachments in the same feed) -
/// this reads whatever shows up instead of throwing and aborting the whole export over a
/// cosmetic metadata field.
/// </summary>
public sealed class FlexibleNullableIntConverter : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.Number:
                if (reader.TryGetInt32(out var intValue))
                {
                    return intValue;
                }
                if (reader.TryGetDouble(out var doubleValue))
                {
                    return (int)Math.Round(doubleValue);
                }
                return null;
            case JsonTokenType.String:
                var text = reader.GetString();
                return int.TryParse(text, out var parsed) ? parsed : null;
            default:
                reader.Skip();
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteNumberValue(value.Value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
