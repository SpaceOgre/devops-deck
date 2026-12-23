using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// A target's <c>when</c>, read in either form: one object of parameters that must all match (the form every profile had
/// before "or" existed: <c>{ "deployApi": "true" }</c>) or a list of such objects of which any one must match
/// (<c>[{ "deployApi": "true" }, { "deployWeb": "true" }]</c>). Written back as one object when there is one group, so a
/// profile or a saved connection without an "or" keeps its form, and as a list otherwise. Values are text, as before: a
/// value of another kind is the reader's "wrong type" error with its line and path. Source-generation safe (no reflection).
/// </summary>
public sealed class WhenGroupsConverter : JsonConverter<IReadOnlyList<IReadOnlyDictionary<string, string>>>
{
    /// <inheritdoc />
    public override bool HandleNull => false;

    /// <inheritdoc />
    public override IReadOnlyList<IReadOnlyDictionary<string, string>>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartObject)
        {
            return [ReadGroup(ref reader)];
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            // No message: the serializer then writes its own "could not be converted", with the path and line.
            throw new JsonException();
        }

        var groups = new List<IReadOnlyDictionary<string, string>>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException();
            }

            groups.Add(ReadGroup(ref reader));
        }

        return groups;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, IReadOnlyList<IReadOnlyDictionary<string, string>> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Count == 1)
        {
            WriteGroup(writer, value[0]);
            return;
        }

        writer.WriteStartArray();
        foreach (var group in value)
        {
            WriteGroup(writer, group);
        }

        writer.WriteEndArray();
    }

    private static Dictionary<string, string> ReadGroup(ref Utf8JsonReader reader)
    {
        var group = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString() ?? string.Empty;
            if (!reader.Read() || reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException();
            }

            // The last of a repeated name wins, as a dictionary property reads it.
            group[name] = reader.GetString() ?? string.Empty;
        }

        return group;
    }

    private static void WriteGroup(Utf8JsonWriter writer, IReadOnlyDictionary<string, string> group)
    {
        writer.WriteStartObject();
        foreach (var (name, text) in group)
        {
            writer.WriteString(name, text);
        }

        writer.WriteEndObject();
    }
}
