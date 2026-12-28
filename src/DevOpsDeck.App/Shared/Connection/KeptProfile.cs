using System.Text;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// The team profiles kept with the current connection, one for each project: their text and name, and writing one to a file. In
/// one place for Settings › Team profile and for what removes them (another project, another organisation, Disconnect), which
/// names them and offers the export first. What names no project is the first project's.
/// </summary>
/// <param name="connection">The connection that keeps it.</param>
/// <param name="askWhere">Asks where to save a file: the dialog's title, the name to start with, the filter's name and its patterns; null when cancelled.</param>
/// <param name="actions">Says what the export did.</param>
/// <param name="log">The app's log.</param>
public sealed class KeptProfile(
    ConnectionService connection, Func<string, string, string, IReadOnlyList<string>, Task<string?>> askWhere, ActionPipeline actions, IAppLog log)
{
    /// <summary>What an offer to export it says on its button.</summary>
    public const string OfferText = "Export the team profile first…";

    /// <summary>
    /// Its text: what the connection kept, else written from its sections; null without either. The project and team are
    /// the connection's, also when the kept text names the ones before. A saved connection whose token is gone has its too.
    /// </summary>
    public string? Text
    {
        get
        {
            var (address, project, team, profile, document) = connection switch
            {
                { Primary: { } current } => (current.Organization.BaseUri.AbsoluteUri, current.Project, current.Team, current.Profile, connection.ProfileDocument),
                { WithoutToken: { } saved } => (saved.OrganizationUrl, saved.Project, saved.Team, saved.Profile ?? ConnectionProfile.None, saved.ProfileDocument),
                _ => (string.Empty, string.Empty, string.Empty, ConnectionProfile.None, null),
            };
            return TextOf(address, project, team, profile, document);
        }
    }

    /// <summary>The same for the profile of <paramref name="project"/>, any of the app's; null without one.</summary>
    public string? TextOf(ActiveConnection project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return connection.Primary?.Key == project.Key ? Text
            : connection.Listed(project.ProjectId) is { } listed ? TextOf(project.Organization.BaseUri.AbsoluteUri, listed) : null;
    }

    /// <summary>Whether <paramref name="project"/> has one, without writing its text.</summary>
    public bool IsKeptOf(ActiveConnection project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return project.Profile != ConnectionProfile.None
            || (connection.Primary?.Key == project.Key ? connection.ProfileDocument : connection.Listed(project.ProjectId)?.ProfileDocument) is not null;
    }

    private static string? TextOf(string address, SavedProject of) => TextOf(address, of.Project, of.Team, of.Profile, of.ProfileDocument);

    private static string? TextOf(string address, string project, string team, ConnectionProfile profile, string? document)
    {
        if (document is not null && ProfileDocument.TryParse(document) is { } root)
        {
            var changed = Align(root, ProfileDocument.ProjectKey, project);
            changed |= Align(root, ProfileDocument.TeamKey, team);
            return changed ? ProfileDocument.Write(root) : document;
        }

        return profile == ConnectionProfile.None
            ? null
            : ProfileDocument.Write(ProfileDocument.FromConnection(profile, address.TrimEnd('/'), project, team));
    }

    // Every project's, in order: those that have one, and those of a saved connection whose token is gone.
    private IReadOnlyList<(string Project, string Text)> All
    {
        get
        {
            IEnumerable<(string Project, string? Text)> all = connection switch
            {
                { Primary: not null } => connection.Projects.Select(p => (p.Project, TextOf(p))),
                { WithoutToken: { } saved } => (saved.MoreProjects ?? []).OfType<SavedProject>().Select(p => (p.Project, TextOf(saved.OrganizationUrl, p))).Prepend((saved.Project, Text)),
                _ => [],
            };
            return [.. all.Where(p => p.Text is not null).Select(p => (p.Project, p.Text!))];
        }
    }

    private bool HasSeveralProjects => connection.Projects.Count > 1;

    /// <summary>Whether the first project has one.</summary>
    public bool Exists => Text is not null;

    /// <summary>Its own name, or null without one.</summary>
    public string? Name => Text is { } text && Read(text)?.Name is { Length: > 0 } name ? name : null;

    /// <summary>It in a sentence: <c>the team profile "Sample"</c>; null without one.</summary>
    public string? InWords => !Exists ? null : Name is { } name ? $"the team profile \"{name}\"" : "the team profile";

    /// <summary>
    /// Every one that goes with the whole connection, in a sentence: <c>the team profile "Sample"</c>, with several
    /// <c>the team profiles of Sample Project and Tailspin Portal</c>; null without any.
    /// </summary>
    public string? AllInWords => All switch
    {
        [] => null,
        [_] when Exists && !HasSeveralProjects => InWords,
        [var only] => $"the team profile of {only.Project}",
        var several => $"the team profiles of {WordText.Join([.. several.Select(p => p.Project)])}",
    };

    /// <summary>The name of the team profile of <paramref name="project"/>, any of the app's: empty for one without a name, null without a profile.</summary>
    public string? NameOf(ActiveConnection project)
    {
        return TextOf(project) is { } text ? Read(text)?.Name ?? string.Empty : null;
    }

    /// <summary>The project whose changes in Settings › Team profile are not applied, or null without any; that page sets it while it is there.</summary>
    public Func<ProjectKey?>? Unapplied { get; set; }

    /// <summary>Whether <paramref name="project"/> has such changes, to its profile or to one just started: they go with it.</summary>
    public bool HasUnappliedOf(ProjectKey project) => Unapplied?.Invoke() is { } key && key == project;

    /// <summary>
    /// Those changes in a sentence, with several projects naming theirs: <c>your changes to the team profile of Tailspin
    /// Portal that are not applied</c>; null without any.
    /// </summary>
    public string? UnappliedInWords => Unapplied?.Invoke() is not { } key ? null
        : HasSeveralProjects && connection.Projects.FirstOrDefault(p => p.Key == key) is { } project
            ? $"your changes to the team profile of {project.Project} that are not applied"
            : "your changes to the team profile that are not applied";

    /// <summary>Whether something of a team profile, of any project, is lost with the connection.</summary>
    public bool IsAtStake => All.Count > 0 || UnappliedInWords is not null;

    /// <summary>
    /// Writes it to a file the user picks: the text as kept (comments included), which never holds the token (checked again
    /// here) or anything per user. True once it is written; a notice says where, or why it was not.
    /// </summary>
    public Task<bool> ExportAsync() => ExportAsync(Text, HasSeveralProjects ? connection.Primary?.Project : null);

    /// <summary>The same for the profile of <paramref name="project"/>, any of the app's.</summary>
    public Task<bool> ExportAsync(ActiveConnection project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return ExportAsync(TextOf(project), HasSeveralProjects ? project.Project : null);
    }

    /// <summary>The same for every project's, one file after the other, before all of them go. True once all are written.</summary>
    public async Task<bool> ExportAllAsync()
    {
        var all = All;
        foreach (var (project, text) in all)
        {
            if (!await ExportAsync(text, all.Count > 1 || HasSeveralProjects ? project : null))
            {
                return false;
            }
        }

        return all.Count > 0;
    }

    // of: the project, named where there are several.
    private async Task<bool> ExportAsync(string? said, string? of)
    {
        if (said is not { } kept)
        {
            actions.ReportFailure("There is no applied profile to export.");
            return false;
        }

        var text = kept.EndsWith('\n') ? kept : kept + "\n";
        if (connection.ContainsSavedToken(text))
        {
            actions.ReportFailure("The profile holds your token, so it was not exported. Take the token out and apply the profile first.");
            return false;
        }

        var profile = of is null ? "the profile" : $"the profile of {of}";
        var path = await askWhere($"Export {profile}", FileName(kept, of), ImportProfile.FilterName, ImportProfile.Patterns);
        if (path is null)
        {
            return false;
        }

        try
        {
            await File.WriteAllTextAsync(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning("profile", $"Export failed: {ex.GetType().Name}.");
            actions.ReportFailure($"Could not write {Path.GetFileName(path)}: {ex.Message}");
            return false;
        }

        log.Info("profile", "Exported the profile to a file.");
        actions.ReportSuccess($"Exported {profile} to {path}. A teammate imports it in Settings › Team profile.");
        return true;
    }

    /// <summary>
    /// Sets the property to <paramref name="value"/> when it names another; true when it changed. With
    /// <paramref name="only"/> it changes only what still names that.
    /// </summary>
    public static bool Align(JsonObject root, string key, string value, string? only = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) is not { } found || root[found] is not { } node)
        {
            return false;
        }

        var named = node is JsonValue text && text.TryGetValue<string>(out var name) ? name : null;
        if (string.Equals(named, value, StringComparison.OrdinalIgnoreCase)
            || (only is not null && !string.Equals(named, only, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        root[found] = JsonValue.Create(value);
        return true;
    }

    private static Profile? Read(string text) => ProfileReader.Check(text, "Profile").Profile;

    // The profile's name (or the team's), as name.profile.json. With the project where there are several: two of the same name
    // would be offered the same file, and the second would take the first one's place.
    private static string FileName(string text, string? of)
    {
        var reading = Read(text);
        var name = reading?.Name is { Length: > 0 } n ? n : reading?.Team is { Length: > 0 } t ? t : "team";
        name = of is null ? name : $"{name} {of}";
        var slug = new string([.. name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')]).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        return $"{(slug.Length == 0 ? "team" : slug)}.profile.json";
    }
}
