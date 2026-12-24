using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// Reads <see cref="SavedConnection.MoreProjects"/> entry by entry. A settings file that cannot be read is replaced by the
/// defaults, connection and all, so an entry this version cannot read (a newer one wrote it, or a hand) costs that entry only.
/// </summary>
internal sealed class MoreProjectsConverter : JsonConverter<IReadOnlyList<SavedProject>>
{
    public override IReadOnlyList<SavedProject>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        if (json.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var projects = json.RootElement.EnumerateArray().Select(ReadOne).OfType<SavedProject>().ToList();
        return projects.Count == 0 ? null : projects;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<SavedProject> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var project in value)
        {
            JsonSerializer.Serialize(writer, project, SettingsJsonContext.Default.SavedProject);
        }

        writer.WriteEndArray();
    }

    private static SavedProject? ReadOne(JsonElement entry)
    {
        try
        {
            return entry.Deserialize(SettingsJsonContext.Default.SavedProject);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>Reads a <see cref="ProjectFollow"/> this version does not know as <see cref="ProjectFollow.Everything"/>: too much is shown, not nothing.</summary>
internal sealed class ProjectFollowConverter : JsonConverter<ProjectFollow>
{
    public override ProjectFollow Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return Enum.TryParse<ProjectFollow>(reader.GetString(), ignoreCase: true, out var follow) && Enum.IsDefined(follow) ? follow : ProjectFollow.Everything;
        }

        reader.Skip();
        return ProjectFollow.Everything;
    }

    public override void Write(Utf8JsonWriter writer, ProjectFollow value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}
