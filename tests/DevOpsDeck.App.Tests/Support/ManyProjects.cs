using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.Fixtures;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// The app connected to up to four projects of one invented organisation, each as busy as the default fixtures' one, and
/// what they ask for over time on a fake clock. The first project's My work is the real page; of the others the lists are
/// held that a My work over all projects needs: approvals, pull requests, runs, and the work items of one followed whole.
/// </summary>
internal sealed class ManyProjects : IDisposable
{
    private readonly DefaultFixtures _fixtures = new();
    private readonly ProjectCopies _transport;
    private readonly List<IDisposable> _held = [];
    private readonly List<Action<bool>> _show = [];
    private readonly MyWorkViewModel _page;
    private readonly NotificationService _notifications;

    /// <param name="others">How each project beside the first is followed.</param>
    /// <param name="notifications">Whether every notification kind is on, for every project.</param>
    /// <param name="paced">Whether the projects beside the first are shown as such; false: each as if it were alone.</param>
    public ManyProjects(IReadOnlyList<ProjectFollow> others, bool notifications, bool paced = true)
    {
        _transport = new ProjectCopies(_fixtures.Capture, _fixtures.Connection);
        Test = TestServices.Over(_transport);
        var first = _fixtures.Connection;
        Test.Services.Settings.Save(new AppSettings(
            Connection: SavedConnection.Create(
                first.Organization.BaseUri.AbsoluteUri, first.Project, first.ProjectId, first.Team, first.TeamId, "Alex Example", DefaultFixtures.Me, first.Profile) with
            {
                MoreProjects = others.Count == 0 ? null
                    : [.. others.Select((follow, at) => SavedProject.Create(
                        ProjectCopies.Name(at + 2), ProjectCopies.Id(at + 2), first.Team, first.TeamId, follow, follow == ProjectFollow.Everything ? first.Profile : null))],
            },
            Notifications: new NotificationSettings(notifications)));
        Test.Secrets.Write(ConnectionService.SecretKey(first.Organization), FixtureMode.Token);
        if (!Test.Services.Connection.LoadSaved())
        {
            throw new InvalidOperationException(Test.Services.Connection.Error);
        }

        _page = new MyWorkViewModel(Test.Services);
        _held.Add(_page);
        foreach (var project in Projects.Skip(1))
        {
            var pulls = Hold(PullRequestLists.Acquire(project, Test.Sync));
            _show.Add(shown => pulls.IsPageVisible = shown);
            var runs = Hold(PipelineRunLists.Acquire(project, Test.Sync, Test.Services.Settings));
            _show.Add(shown => runs.IsPageVisible = shown);
            var approvals = Hold(ApprovalLists.Acquire(project, Test.Sync));
            _show.Add(shown => approvals.IsPageVisible = shown);
            (pulls.IsBeside, runs.IsBeside, approvals.IsBeside) = (paced, paced, paced);
            if (project.Follow == ProjectFollow.Everything)
            {
                var items = Hold(WorkItemLists.Acquire(project, Test.Sync));
                _show.Add(shown => items.IsPageVisible = shown);
                // Home reads the deploy targets too while an approval waits for me, as one does here.
                var targets = Hold(DeploymentLists.Acquire(project, Test.Sync));
                _show.Add(shown => targets.IsPageVisible = shown);
                (items.IsBeside, targets.IsBeside) = (paced, paced);
            }
        }

        _notifications = new NotificationService(
            [.. PullRequestNotifications.Feeds(), .. PipelineNotifications.Feeds(), WorkItemNotifications.Feed()], Test.Services, new RecordingNavigator());
        _notifications.Start();
    }

    public TestServices Test { get; }

    public IReadOnlyList<ActiveConnection> Projects => Test.Services.Connection.Projects;

    /// <summary>Every request so far: when, and of which project (1 for the first).</summary>
    public IReadOnlyList<(DateTimeOffset At, int Project, string Uri)> Sent => [.. _transport.Sent.Select(s => (s.At, Math.Max(s.Project, 1), s.Uri))];

    /// <summary>The most requests that were on their way at once.</summary>
    public int MostAtOnce => _transport.MostAtOnce;

    public void Show(bool shown)
    {
        if (shown)
        {
            _page.OnShown();
        }
        else
        {
            _page.OnHidden();
        }

        _show.ForEach(show => show(shown));
    }

    /// <summary>Lets <paramref name="time"/> pass in steps of fifteen seconds, which every interval is a multiple of, each list's reads done before the next.</summary>
    public async Task PassAsync(TimeSpan time)
    {
        for (var passed = TimeSpan.Zero; passed < time; passed += TimeSpan.FromSeconds(15))
        {
            Test.Time.Advance(TimeSpan.FromSeconds(15));
            _transport.Now = Test.Time.GetUtcNow();
            await SettleAsync();
        }
    }

    public async Task SettleAsync()
    {
        // The timers that fired go on first: a list says that it is busy once it does.
        await Task.Yield();
        await Test.Sync.WhenSettledAsync();
        await _notifications.WhenIdleAsync();
        await Test.Sync.WhenSettledAsync();
    }

    public void Dispose()
    {
        _notifications.Dispose();
        _held.ForEach(h => h.Dispose());
        Test.Dispose();
        _transport.Dispose();
        _fixtures.Dispose();
    }

    private T Hold<T>(T held)
        where T : IDisposable
    {
        _held.Add(held);
        return held;
    }
}
