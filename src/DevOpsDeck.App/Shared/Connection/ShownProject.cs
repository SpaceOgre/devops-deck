using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// The project the pages of one project show (Sprints, Releases): one for the window, chosen in the row of projects or its
/// keys, and kept in the settings while there are several. It decides which page is made and shown, and nothing else: what is on a page, in a
/// dialog or on its way has the connection it was made with, so another project shown meanwhile never changes where
/// something is sent.
/// </summary>
public sealed class ShownProject
{
    private readonly ConnectionService _connections;
    private readonly SettingsStore _settings;

    // The project shown last, which stays shown when the projects change.
    private Guid? _last;

    public ShownProject(ConnectionService connections, SettingsStore settings)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <summary>The project shown: the one chosen last while the app works with it, else the first; null without a connection.</summary>
    public ActiveConnection? Connection =>
        _settings.Current.ShownProject is { } chosen && _connections.Projects.FirstOrDefault(p => p.ProjectId == chosen) is { } shown
            ? shown
            : _connections.Primary;

    /// <summary>
    /// The projects are others than before. The one shown stays, by its own id, also when another is the first now. One that is
    /// gone is forgotten: else it would show by itself when it is added again. With one project nothing is kept. A saved
    /// connection that could not be loaded (its token cannot be read) says nothing about its projects, so the choice waits for it.
    /// </summary>
    public void Follow()
    {
        var chosen = _settings.Current.ShownProject;
        var projects = _connections.Projects;
        if (projects.Count == 0 && _settings.Current.Connection is not null)
        {
            return;
        }

        bool IsHere(Guid? id) => projects.Any(p => p.ProjectId == id);
        var kept = projects.Count < 2 ? null : IsHere(chosen) ? chosen : IsHere(_last) ? _last : null;
        if (kept != chosen)
        {
            _ = _settings.Update(s => s with { ShownProject = kept });
        }

        _last = Connection?.ProjectId;
    }

    /// <summary>Shows <paramref name="project"/> from now on; false for one the app does not work with (any more).</summary>
    public bool Show(ActiveConnection project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (_connections.Now(project) is not { } now)
        {
            return false;
        }

        _last = now.ProjectId;
        Guid? chosen = _connections.Projects.Count > 1 ? now.ProjectId : null;
        if (_settings.Current.ShownProject != chosen)
        {
            _ = _settings.Update(s => s with { ShownProject = chosen });
        }

        return true;
    }
}
