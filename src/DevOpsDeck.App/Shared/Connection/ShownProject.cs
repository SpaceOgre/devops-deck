using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// The project the pages of one project show (Sprints, Releases): one for the window, chosen in the row of projects or its
/// keys, and kept in the settings. It decides which page is made and shown, and nothing else: what is on a page, in a
/// dialog or on its way has the connection it was made with, so another project shown meanwhile never changes where
/// something is sent.
/// </summary>
public sealed class ShownProject
{
    private readonly ConnectionService _connections;
    private readonly SettingsStore _settings;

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
    /// Forgets the choice once it says nothing any more: its project is the first now, or none of the app's. Else a project
    /// added again would show by itself.
    /// </summary>
    public void Forget()
    {
        if (_settings.Current.ShownProject is { } chosen && _connections.Projects.All(p => p.IsFirst || p.ProjectId != chosen))
        {
            _ = _settings.Update(s => s with { ShownProject = null });
        }
    }

    /// <summary>Shows <paramref name="project"/> from now on; false for one the app does not work with (any more).</summary>
    public bool Show(ActiveConnection project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (_connections.Now(project) is not { } now)
        {
            return false;
        }

        // The first is what shows without a choice, so with one project nothing is ever written.
        Guid? chosen = now.IsFirst ? null : now.ProjectId;
        if (_settings.Current.ShownProject != chosen)
        {
            _ = _settings.Update(s => s with { ShownProject = chosen });
        }

        return true;
    }
}
