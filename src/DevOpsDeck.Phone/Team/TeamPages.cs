using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.Phone.Team;

/// <summary>The tabs of the Pipelines place.</summary>
public enum PipelinesTab
{
    Runs,
    Deployments,
    Releases,
}

/// <summary>An environment as the profile names it and colours it.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Tone">Its badge.</param>
/// <param name="Colour">A colour that has no badge of its own: a dot beside a neutral one. Else null.</param>
public sealed record EnvironmentName(string Name, BadgeTone Tone, HexColour? Colour)
{
    internal static EnvironmentName Of(ConnectionProfile profile, string name) =>
        new(name, EnvironmentTone.Of(profile, name), EnvironmentTone.ColourOf(profile, name));
}

/// <summary>
/// What a team profile adds to the Pipelines place: what runs where, and the versions. Each has its tab only when the
/// profile has what it needs. Both only read.
/// </summary>
public sealed class TeamPages
{
    private readonly Dictionary<string, ReleasePage> _versions = new(StringComparer.Ordinal);

    internal TeamPages(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
    {
        Connection = connection;
        Deployments = connection.Profile.HasDeployments ? new DeploymentsPage(connection, store, time) : null;
        Releases = connection.Profile.HasVersioning ? new ReleasesPage(connection, Deployments, store, time) : null;
        Tabs = [PipelinesTab.Runs, .. Deployments is null ? Array.Empty<PipelinesTab>() : [PipelinesTab.Deployments], .. Releases is null ? Array.Empty<PipelinesTab>() : [PipelinesTab.Releases]];
    }

    /// <summary>Raised when another tab is shown.</summary>
    public event Action? Changed;

    public DeploymentsPage? Deployments { get; }

    public ReleasesPage? Releases { get; }

    public IReadOnlyList<PipelinesTab> Tabs { get; }

    /// <summary>The tab shown: the same one when the place is gone back to.</summary>
    public PipelinesTab Tab { get; private set; }

    internal ActiveConnection Connection { get; }

    public void Show(PipelinesTab tab)
    {
        if (Tabs.Contains(tab))
        {
            Tab = tab;
            Changed?.Invoke();
        }
    }

    /// <summary>The page of a version: the same one while it is open; null when the profile does not say how versions are tagged.</summary>
    public ReleasePage? Release(string version)
    {
        if (Releases is not { } releases)
        {
            return null;
        }

        if (!_versions.TryGetValue(version, out var page))
        {
            _versions[version] = page = new ReleasePage(version, releases);
        }

        return page;
    }

    internal async Task ShowStoredAsync()
    {
        await (Deployments?.ShowStoredAsync() ?? Task.CompletedTask);
        await (Releases?.ShowStoredAsync() ?? Task.CompletedTask);
    }

    internal void Keep(IReadOnlyList<Screen> screens)
    {
        foreach (var (version, page) in _versions.Where(p => !screens.Contains(new ReleaseScreen(p.Key))).ToList())
        {
            page.Close();
            _versions.Remove(version);
        }
    }

    internal void Stop()
    {
        foreach (var page in _versions.Values)
        {
            page.Close();
        }

        Releases?.Stop();
        Deployments?.Stop();
    }
}
