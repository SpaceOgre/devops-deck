using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Storage;

// An enum read back from what the phone stored, or from Android's saved state, may hold a value this build does not know:
// of a newer or an older version of the app. The serializer takes any number as it comes, and a switch that names every
// case would then throw. Every enum a stored type can reach has one of these (StoredEnumTests).

/// <summary>Written as a name. Anything else makes what is read unreadable, so it counts as not stored.</summary>
internal sealed class StoredName<T>() : JsonStringEnumConverter<T>(namingPolicy: null, allowIntegerValues: false)
    where T : struct, Enum;

/// <summary>Written as a number. One without a name makes what is read unreadable, so it counts as not stored.</summary>
internal sealed class StoredNumber<T> : JsonConverter<T>
    where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number))
        {
            var value = (T)Enum.ToObject(typeof(T), number);
            if (Enum.IsDefined(value))
            {
                return value;
            }
        }

        throw new JsonException($"Not a {typeof(T).Name}.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture));
}

/// <summary>
/// One setting, written as a name: a value this build does not know is read as <paramref name="unset"/>, and the other
/// settings stay.
/// </summary>
internal abstract class StoredSetting<T>(T unset) : JsonConverter<T>
    where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String
            && Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var value) && Enum.IsDefined(value))
        {
            return value;
        }

        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number))
        {
            var numbered = (T)Enum.ToObject(typeof(T), number);
            return Enum.IsDefined(numbered) ? numbered : unset;
        }

        reader.Skip();
        return unset;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

internal sealed class StoredTheme() : StoredSetting<ThemeChoice>(ThemeChoice.AsThePhone);

internal sealed class StoredPartState() : StoredSetting<PartState>(PartState.Unknown);

internal sealed class StoredPipelinesTab() : StoredSetting<Team.PipelinesTab>(Team.PipelinesTab.Runs);
