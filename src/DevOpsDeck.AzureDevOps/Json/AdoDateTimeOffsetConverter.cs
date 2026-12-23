using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.AzureDevOps.Json;

/// <summary>
/// Reads the date formats Azure DevOps sends: ISO 8601 with an offset (<c>2026-11-09T00:00:00Z</c>), ISO 8601
/// without one (<c>2026-11-09T00:00:00</c>, read as UTC rather than local time), with or without fractions,
/// and the old <c>/Date(1762646400000)/</c> form. Writes ISO 8601 (round-trip format).
/// </summary>
public sealed class AdoDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const string MsDatePrefix = "/Date(";
    private const string MsDateSuffix = ")/";

    /// <inheritdoc />
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"Expected a date string, got {reader.TokenType}.");
        }

        var text = reader.GetString()!.Trim();
        if (text.StartsWith(MsDatePrefix, StringComparison.Ordinal) && text.EndsWith(MsDateSuffix, StringComparison.Ordinal))
        {
            var inner = text[MsDatePrefix.Length..^MsDateSuffix.Length];
            // "/Date(1762646400000+0100)/": the offset is informational; the number is UTC milliseconds.
            var end = inner.IndexOfAny(['+', '-'], 1);
            var milliseconds = end < 0 ? inner : inner[..end];
            if (long.TryParse(milliseconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms))
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(ms);
            }
        }
        else if (DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces,
            out var value))
        {
            return value;
        }

        throw new JsonException($"'{text}' is not a date Azure DevOps is known to send.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString("O", CultureInfo.InvariantCulture));
    }
}
