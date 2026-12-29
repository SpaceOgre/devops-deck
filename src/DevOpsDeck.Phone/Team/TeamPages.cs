using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.Phone.WorkItems;
using DevOpsDeck.Phone.Writing;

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
/// profile has what it needs. Both only read: an approval that waits is answered on its own page (<see cref="Pipelines.ApprovalPage"/>), and a
/// deployment is started from its own screens (<see cref="DeployPage"/>).
/// </summary>
public sealed class TeamPages
{
    private readonly Dictionary<string, ReleasePage> _versions = new(StringComparer.Ordinal);

    private readonly Dictionary<DeployScreen, DeployPage> _deploys = [];
    private readonly DateTimeOffset _since;
    private readonly DeploymentStarts _starts;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;

    /// <param name="connection">The connection, with the profile.</param>
    /// <param name="others">The connection of every other screen, which reads the team's backlog levels.</param>
    /// <param name="starts">What starts a deployment.</param>
    /// <param name="store">What the phone keeps.</param>
    /// <param name="time">The clock.</param>
    /// <param name="since">When the profile was chosen: what was read before that was read for another one.</param>
    internal TeamPages(ActiveConnection connection, ActiveConnection others, DeploymentStarts starts, ISnapshotStore store, TimeProvider time, DateTimeOffset since = default)
    {
        (_since, _starts, _store, _time) = (since, starts, store, time);
        Connection = connection;
        Deployments = connection.Profile.HasDeployments ? new DeploymentsPage(connection, AnsweredApprovals.For(others), store, time) { Moment = () => starts.Moment } : null;
        Deployments?.WasRead += starts.Seen;
        Releases = connection.Profile.HasVersioning ? new ReleasesPage(connection, others, Deployments, store, time) : null;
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

    /// <summary>The first screen of a deployment: the same page while it is open; null without deploy targets.</summary>
    public DeployPage? Deploy(DeployScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (Deployments is not { } deployments)
        {
            return null;
        }

        if (!_deploys.TryGetValue(screen, out var page))
        {
            _deploys[screen] = page = new DeployPage(screen.Kind, screen.Target, this, deployments, _starts, _store, _time);
        }

        return page;
    }

    internal async Task ShowStoredAsync()
    {
        await (Deployments?.ShowStoredAsync(_since) ?? Task.CompletedTask);
        await (Releases?.ShowStoredAsync(_since) ?? Task.CompletedTask);
    }

    internal void Keep(IReadOnlyList<Screen> screens)
    {
        foreach (var (version, page) in _versions.Where(p => !screens.Contains(new ReleaseScreen(p.Key))).ToList())
        {
            page.Close();
            _versions.Remove(version);
        }

        foreach (var (screen, page) in _deploys.Where(p => !screens.Contains(p.Key)).ToList())
        {
            page.Close();
            _deploys.Remove(screen);
        }
    }

    /// <summary>The state of a work item was changed: to what, or null when that is not known.</summary>
    internal void Outdate(ChangedState? now)
    {
        Releases?.ForgetContents();
        foreach (var page in _versions.Values)
        {
            page.Outdate(now);
        }
    }

    internal void Stop()
    {
        foreach (var page in _versions.Values)
        {
            page.Close();
        }

        foreach (var page in _deploys.Values)
        {
            page.Close();
        }

        _deploys.Clear();
        Deployments?.WasRead -= _starts.Seen;
        Releases?.Stop();
        Deployments?.Stop();
    }
}
