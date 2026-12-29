using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.Phone.Storage;

public enum ThemeChoice
{
    AsThePhone,
    Light,
    Dark,
}

/// <summary>One of the phone's projects, with what was chosen and found out for it alone. Never the token.</summary>
/// <param name="Connection">The project, its team and the person.</param>
public sealed record PhoneProject(PhoneConnection Connection)
{
    /// <summary>
    /// Votes, auto-complete, publishing drafts, descriptions and pictures of pull requests from the phone. Off until the person turns it on, and again for another
    /// person.
    /// </summary>
    public bool ChangePullRequests { get; init; }

    /// <summary>Starting deployments from the phone, turned on as <see cref="ChangePullRequests"/> is, and only after Android said who it is.</summary>
    public bool StartDeployments { get; init; }

    /// <summary>What a check and the writes showed of the stored token in this project; null when nothing is known. Never the token.</summary>
    public TokenNotes? AboutToken { get; init; }

    /// <summary>The two letters it is known by (<see cref="ProjectLetters"/>), which stay when another project comes.</summary>
    public string Letters { get; init; } = string.Empty;

    /// <summary>The tab the Pipelines place was last on; it opens there, when the team profile still gives that tab.</summary>
    public PipelinesTab PipelinesTab { get; init; }

    /// <summary>The line in Pipelines that deployments and releases need a team profile was closed by its cross.</summary>
    public bool ProfileLineHidden { get; init; }

    /// <summary>Whether the calendar over the releases is folded away; null until the person chose.</summary>
    public bool? CalendarFolded { get; init; }
}

/// <summary>A write that was still on its way when the person went to another project: to be said once, also after a restart.</summary>
/// <param name="ProjectId">The project it is in.</param>
/// <param name="Words">What may have been sent, with the project's name. Never what was written.</param>
public sealed record LetGoWrite(Guid ProjectId, string Words);

/// <summary>What the person chose, and the projects the phone has. Never the token.</summary>
public sealed record PhoneSettings
{
    /// <summary>The projects, in the order they were added: all of one organisation and one person.</summary>
    [JsonConverter(typeof(StoredProjects))]
    public IReadOnlyList<PhoneProject> Projects { get; init; } = [];

    /// <summary>The project on screen, by its id. One that is not there any more counts as the first.</summary>
    public Guid? ShownProject { get; init; }

    /// <summary>The project on screen; null while the phone is not connected.</summary>
    [JsonIgnore]
    public PhoneProject? Shown => Find(ShownProject) ?? (Projects.Count > 0 ? Projects[0] : null);

    /// <summary>What the project on screen is; null while the phone is not connected.</summary>
    [JsonIgnore]
    public PhoneConnection? Connection => Shown?.Connection;

    /// <summary>Writes whose end is not known and that the person was not told of yet.</summary>
    public IReadOnlyList<LetGoWrite> LetGo { get; init; } = [];

    /// <summary>Android asks who it is when the app is opened, and after a minute away from it (<see cref="LockRule"/>).</summary>
    public bool AskFingerprint { get; init; }

    /// <summary>Nothing of the app in the list of recent apps, and no screenshots.</summary>
    public bool HideContent { get; init; }

    public ThemeChoice Theme { get; init; }

    /// <summary>Keep the lists between two starts (<see cref="ListStore"/>).</summary>
    public bool RememberLists { get; init; } = true;

    /// <summary>A changed file shows all its lines, not only those beside a change.</summary>
    public bool WholeFile { get; init; }

    /// <summary>The line under an open pull request that says <see cref="Writing.SwitchLine.Words"/> was closed by its cross: for every project, and for good.</summary>
    public bool SwitchLineHidden { get; init; }

    /// <summary>
    /// Everything was to be removed while an answer to an approval was on its way, and nobody has heard what became of it. With a
    /// connection the removing is not done yet: the next start does it. Without one it is said, until the phone is connected again.
    /// </summary>
    public bool LeftUnheard { get; init; }

    /// <summary>What <see cref="LeftUnheard"/> is about is a deployment that was started, not an answer.</summary>
    public bool LeftUnheardIsRun { get; init; }

    /// <summary>What <see cref="LeftUnheard"/> is about is a new tag, and neither of the two.</summary>
    public bool LeftUnheardIsTag { get; init; }

    /// <summary>The run it is of when that deployment is a roll back, else null.</summary>
    public int? LeftUnheardRollBack { get; init; }

    /// <summary>The pipelines hidden from the list of runs, per project, by the desktop's rules; null: none.</summary>
    public IReadOnlyList<HiddenPipelines>? HiddenPipelines { get; init; }

    /// <summary>One of the phone's projects, or null.</summary>
    public PhoneProject? Find(Guid? project) => Projects.FirstOrDefault(p => p.Connection.ProjectId == project);

    /// <summary>These settings with one project changed; the others, and an id that is not there, stay as they are.</summary>
    public PhoneSettings With(Guid project, Func<PhoneProject, PhoneProject> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return this with { Projects = [.. Projects.Select(p => p.Connection.ProjectId == project ? change(p) : p)] };
    }

    /// <summary>These settings with the project on screen changed.</summary>
    public PhoneSettings WithShown(Func<PhoneProject, PhoneProject> change) => Shown is { } shown ? With(shown.Connection.ProjectId, change) : this;
}

public enum SettingsState
{
    /// <summary>There is no file: the app was not used before.</summary>
    None,

    Read,

    /// <summary>There is a file, and it could not be read now. Another try may work, so nothing is deleted for it.</summary>
    Unreadable,
}

/// <summary>The settings as a small file in the app's private folder that no backup takes.</summary>
public sealed class SettingsFile(string file)
{
    /// <summary>
    /// The settings, and whether that is what the file says. One that cannot be read asks who it is before anything else:
    /// it may have said so, and a damaged file must not open what was closed.
    /// </summary>
    public (PhoneSettings Settings, SettingsState State) Read()
    {
        if (!File.Exists(file))
        {
            return (new PhoneSettings(), SettingsState.None);
        }

        try
        {
            if (Read(File.ReadAllBytes(file)) is { } settings)
            {
                return (settings, SettingsState.Read);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Said by the state.
        }

        return (new PhoneSettings { AskFingerprint = true }, SettingsState.Unreadable);
    }

    // Written by a version with one project (up to 0.9.4), it has that one beside the rest. It is read as it is each time, until
    // something is written: nothing is lost when the phone stops in between.
    private static PhoneSettings? Read(byte[] content)
    {
        if (JsonSerializer.Deserialize(content, SettingsJsonContext.Default.PhoneSettings) is not { } settings)
        {
            return null;
        }

        return settings.Projects.Count == 0 && JsonSerializer.Deserialize(content, SettingsJsonContext.Default.OneProject) is { Connection: { } connection } one
            ? settings with
            {
                Projects = [new PhoneProject(connection) { ChangePullRequests = one.ChangePullRequests, AboutToken = one.AboutToken, Letters = ProjectLetters.Of(connection.Project, []) }],
                ShownProject = connection.ProjectId,
            }
            : settings;
    }

    public void Write(PhoneSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var half = file + ".new";
        using (var stream = new FileStream(half, FileMode.Create))
        {
            JsonSerializer.Serialize(stream, settings, SettingsJsonContext.Default.PhoneSettings);

            // Else a phone that stops now can have the new name without what is in the file.
            stream.Flush(flushToDisk: true);
        }

        File.Move(half, file, overwrite: true);
    }
}

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, UseStringEnumConverter = true, Converters =
    [
        typeof(StoredTheme),
        typeof(StoredPartState),
        typeof(StoredPipelinesTab),
    ])]
[JsonSerializable(typeof(PhoneSettings))]
[JsonSerializable(typeof(PhoneProject))]
[JsonSerializable(typeof(OneProject))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>What the settings of a version with one project said of it.</summary>
internal sealed record OneProject
{
    public PhoneConnection? Connection { get; init; }

    public bool ChangePullRequests { get; init; }

    public TokenNotes? AboutToken { get; init; }
}

/// <summary>
/// The projects in the settings, each read by itself: a damaged one costs itself and no other. When none of them can be read the whole
/// file counts as one that cannot be, as "no project" would remove the token.
/// </summary>
internal sealed class StoredProjects : JsonConverter<IReadOnlyList<PhoneProject>>
{
    public override IReadOnlyList<PhoneProject> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var all = JsonDocument.ParseValue(ref reader);
        if (all.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException();
        }

        List<PhoneProject> projects = [];
        foreach (var one in all.RootElement.EnumerateArray())
        {
            try
            {
                if (one.Deserialize(SettingsJsonContext.Default.PhoneProject) is { } project && !projects.Exists(p => p.Connection.ProjectId == project.Connection.ProjectId))
                {
                    projects.Add(project);
                }
            }
            catch (JsonException)
            {
                // It is left out.
            }
        }

        return projects.Count > 0 || all.RootElement.GetArrayLength() == 0 ? projects : throw new JsonException();
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<PhoneProject> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var project in value)
        {
            JsonSerializer.Serialize(writer, project, SettingsJsonContext.Default.PhoneProject);
        }

        writer.WriteEndArray();
    }
}
