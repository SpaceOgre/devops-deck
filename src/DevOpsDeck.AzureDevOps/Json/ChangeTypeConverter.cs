using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.AzureDevOps.Json;

/// <summary>
/// Reads a <see cref="VersionControlChangeType"/>: flags that Azure DevOps sends as comma-separated names
/// (<c>"edit, rename"</c>, the documented form), a single name, or a number. Unknown names are ignored, so a new flag
/// never breaks the file list. Writes the names, comma-separated, camelCase.
/// </summary>
public sealed class ChangeTypeConverter : JsonConverter<VersionControlChangeType>
{
    private static readonly Dictionary<string, VersionControlChangeType> _byName = Enum.GetValues<VersionControlChangeType>()
        .ToDictionary(value => value.ToString(), value => value, StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public override VersionControlChangeType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var number) ? (VersionControlChangeType)number : VersionControlChangeType.None;
            case JsonTokenType.String:
                return Parse(reader.GetString());
            case JsonTokenType.Null:
                return VersionControlChangeType.None;
            default:
                throw new JsonException($"Expected a name or a number for {nameof(VersionControlChangeType)}, got {reader.TokenType}.");
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, VersionControlChangeType value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var names = Enum.GetValues<VersionControlChangeType>()
            .Where(flag => flag != VersionControlChangeType.None && value.HasFlag(flag))
            .Select(flag => JsonNamingPolicy.CamelCase.ConvertName(flag.ToString()));
        writer.WriteStringValue(string.Join(", ", names));
    }

    /// <summary>Reads <c>"edit, rename"</c>, <c>"add"</c> or <c>"10"</c>.</summary>
    public static VersionControlChangeType Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return VersionControlChangeType.None;
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return (VersionControlChangeType)number;
        }

        var result = VersionControlChangeType.None;
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (_byName.TryGetValue(part, out var flag))
            {
                result |= flag;
            }
        }

        return result;
    }
}
