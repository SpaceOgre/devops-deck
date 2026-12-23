using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.AzureDevOps.Json;

/// <summary>
/// Reads an enum that Azure DevOps sends as a name (<c>"current"</c>, the usual REST form) or as a number
/// (<c>1</c>, as some endpoints and the .NET SDK do), case-insensitively. A value the enum does not know
/// maps to its <c>Unknown</c> member instead of throwing, so a new value on the server never breaks a view.
/// Writes the camelCase name.
/// </summary>
/// <remarks>
/// Put it on the enum: <c>[JsonConverter(typeof(TolerantEnumConverter&lt;IterationTimeFrame&gt;))]</c>.
/// The enum must have a member named <c>Unknown</c>; give the other members the numbers Azure DevOps uses.
/// </remarks>
public sealed class TolerantEnumConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    private static readonly TEnum _unknown = Enum.TryParse<TEnum>("Unknown", ignoreCase: false, out var unknown)
        && Enum.GetName(unknown) == "Unknown"
            ? unknown
            : throw new InvalidOperationException($"{typeof(TEnum).Name} needs a member named Unknown to use {nameof(TolerantEnumConverter<>)}.");

    private static readonly Dictionary<string, TEnum> _byName = Enum.GetNames<TEnum>()
        .ToDictionary(name => name, Enum.Parse<TEnum>, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<long, TEnum> _byNumber = Enum.GetValues<TEnum>()
        .GroupBy(value => Convert.ToInt64(value, CultureInfo.InvariantCulture))
        .ToDictionary(group => group.Key, group => group.First());

    /// <inheritdoc />
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var text = reader.GetString();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return _unknown;
                }

                if (_byName.TryGetValue(text.Trim(), out var named))
                {
                    return named;
                }

                return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? FromNumber(parsed)
                    : _unknown;
            case JsonTokenType.Number:
                return reader.TryGetInt64(out var number) ? FromNumber(number) : _unknown;
            case JsonTokenType.Null:
                return _unknown;
            default:
                throw new JsonException($"Expected a name or a number for {typeof(TEnum).Name}, got {reader.TokenType}.");
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var name = Enum.GetName(value);
        if (name is null)
        {
            writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
            return;
        }

        writer.WriteStringValue(JsonNamingPolicy.CamelCase.ConvertName(name));
    }

    private static TEnum FromNumber(long number) => _byNumber.TryGetValue(number, out var value) ? value : _unknown;
}
