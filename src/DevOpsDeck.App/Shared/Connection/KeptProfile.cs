using System.Text;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// The team profile kept with the current connection: its text and name, and writing it to a file. In one place for
/// Settings › Team profile and for what removes it (another project, another organisation, Disconnect), which names it and
/// offers the export first.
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

    /// <summary>Whether the connection has one.</summary>
    public bool Exists => Text is not null;

    /// <summary>Its own name, or null without one.</summary>
    public string? Name => Text is { } text && Read(text)?.Name is { Length: > 0 } name ? name : null;

    /// <summary>It in a sentence: <c>the team profile "Sample"</c>; null without one.</summary>
    public string? InWords => !Exists ? null : Name is { } name ? $"the team profile \"{name}\"" : "the team profile";

    /// <summary>The name of the team profile of <paramref name="project"/>, any of the app's: empty for one without a name, null without a profile.</summary>
    public string? NameOf(ActiveConnection project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var text = project.IsFirst ? Text
            : connection.Listed(project.ProjectId) is { } listed ? TextOf(project.Organization.BaseUri.AbsoluteUri, listed.Project, listed.Team, listed.Profile, listed.ProfileDocument) : null;
        return text is null ? null : Read(text)?.Name ?? string.Empty;
    }

    /// <summary>Whether Settings › Team profile holds changes that are not applied; that page sets it while it is there.</summary>
    public Func<bool>? Unapplied { get; set; }

    /// <summary>Whether there are such changes, to a profile or to one just started: they go with the connection.</summary>
    public bool HasUnapplied => Unapplied?.Invoke() == true;

    /// <summary>Whether something of a team profile is lost with the connection.</summary>
    public bool IsAtStake => Exists || HasUnapplied;

    /// <summary>
    /// Writes it to a file the user picks: the text as kept (comments included), which never holds the token (checked again
    /// here) or anything per user. True once it is written; a notice says where, or why it was not.
    /// </summary>
    public Task<bool> ExportAsync() => ExportAsync(null);

    /// <summary>The same for the profile of <paramref name="listed"/>, a project beside the first; null: the connection's.</summary>
    public async Task<bool> ExportAsync(SavedProject? listed)
    {
        var said = listed is null
            ? Text
            : TextOf(connection.Primary?.Organization.BaseUri.AbsoluteUri ?? string.Empty, listed.Project, listed.Team, listed.Profile, listed.ProfileDocument);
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

        var path = await askWhere("Export the profile", FileName(kept), ImportProfile.FilterName, ImportProfile.Patterns);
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
        actions.ReportSuccess($"Exported the profile to {path}. A teammate imports it in Settings › Team profile.");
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

    // The profile's name (or the team's), as name.profile.json.
    private static string FileName(string text)
    {
        var reading = Read(text);
        var name = reading?.Name is { Length: > 0 } n ? n : reading?.Team is { Length: > 0 } t ? t : "team";
        var slug = new string([.. name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')]).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        return $"{(slug.Length == 0 ? "team" : slug)}.profile.json";
    }
}
