using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>Notifications of several projects: each checked and remembered apart, and a click that opens the right project's item.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectNotificationTests
{
    private sealed class FakeFeed : INotificationFeed
    {
        public event EventHandler<NotificationCheck>? Checked;

        public bool Disposed { get; private set; }

        public void Raise(params string[] ids) => Checked?.Invoke(this, new NotificationCheck(context => new NotificationResult(
            [.. ids.Select(i => "review:" + i)],
            [.. ids.Where(i => !context.IsSeen("review:" + i)).Select(i => new NotificationEvent(
                NotificationKind.ReviewRequested, "review:" + i, new ItemRef("pullrequest", i), new NotificationText("Review", i), new NotificationText("Review", i), context.Now))])));

        public void Dispose() => Disposed = true;
    }

    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            Test = Two.Services();
            Test.Services.Settings.Update(s => s with { Notifications = new NotificationSettings(true, NotificationKindSettings.Default, NotificationTextMode.Titles) });
            Service = new NotificationService(
                [new NotificationFeed(NotificationKind.ReviewRequested, "pullrequests", (of, _, _) => Track(of)) { Area = AccessArea.PullRequests }],
                Test.Services,
                Navigator);
            Service.Start();
        }

        public TwoProjects Two { get; } = new();

        public TestServices Test { get; }

        public RecordingNavigator Navigator { get; } = new();

        public NotificationService Service { get; }

        public List<(ActiveConnection Of, FakeFeed Feed)> Feeds { get; } = [];

        public ConnectionService Connections => Test.Services.Connection;

        public List<NotificationToast> Shown => Test.Notifier.Shown;

        public async Task RaiseAsync(ActiveConnection of, params string[] ids)
        {
            Feeds.Last(f => f.Of.Key == of.Key).Feed.Raise(ids);
            await Service.WhenIdleAsync();
        }

        private FakeFeed Track(ActiveConnection of)
        {
            var feed = new FakeFeed();
            Feeds.Add((of, feed));
            return feed;
        }

        public void Dispose()
        {
            Service.Dispose();
            Test.Dispose();
            Two.Dispose();
        }
    }

    [Test]
    public async Task Each_project_has_its_own_silent_start_and_memory_and_its_toasts_name_it()
    {
        using var setup = new Setup();
        var (first, second) = (setup.Connections.Projects[0], setup.Connections.Projects[1]);
        await setup.RaiseAsync(first, "1");
        await setup.RaiseAsync(first, "1", "2");
        await setup.RaiseAsync(second, "2", "3");
        await Assert.That(setup.Shown.Single().Item).IsEqualTo(new ItemRef("pullrequest", "2"));

        await setup.RaiseAsync(second, "2", "3", "4");
        await setup.RaiseAsync(first, "1", "2", "4");

        await Assert.That(setup.Shown.Skip(1).Select(t => t.Item!.Value)).IsEquivalentTo([new ItemRef("pullrequest", "4") { Project = second.ProjectId }, new ItemRef("pullrequest", "4")]);
        await Assert.That(setup.Shown.Select(t => NotificationActivation.Format(t)).Distinct().Count()).IsEqualTo(3);

        // Many at once: a summary of each project, which do not replace each other in the notification centre.
        await setup.RaiseAsync(second, [.. Enumerable.Range(10, 9).Select(i => $"{i}")]);
        await setup.RaiseAsync(first, [.. Enumerable.Range(10, 9).Select(i => $"{i}")]);
        var summaries = setup.Shown.TakeLast(2).ToList();
        await Assert.That(summaries.All(t => t.Item is null)).IsTrue();
        await Assert.That(ToastContent.Tag(summaries[0])).IsNotEqualTo(ToastContent.Tag(summaries[1]));
    }

    [Test]
    public async Task A_toast_says_its_project_only_while_there_are_several()
    {
        using var setup = new Setup();
        var (first, second) = (setup.Connections.Projects[0], setup.Connections.Projects[1]);
        await setup.RaiseAsync(first, "1");
        await setup.RaiseAsync(second, "1");
        await setup.RaiseAsync(first, "1", "2");
        await setup.RaiseAsync(second, "1", "2");
        await Assert.That(string.Join(", ", setup.Shown.Select(t => t.Title))).IsEqualTo("Review · Sample Project, Review · Billing Engine");

        await setup.Connections.RemoveProjectAsync(second.Key);
        await setup.RaiseAsync(first, "1", "2", "3");
        await Assert.That(setup.Shown[^1].Title).IsEqualTo("Review");
    }

    [Test]
    public async Task A_project_removed_and_added_again_starts_silent_and_tells_no_old_thing_as_new()
    {
        using var setup = new Setup();
        var second = setup.Connections.Projects[1];
        var saved = setup.Test.Services.Settings.Current.Connection!.MoreProjects!.Single();
        await setup.RaiseAsync(second, "1");
        await setup.RaiseAsync(second, "1", "2");
        await Assert.That(setup.Shown.Count).IsEqualTo(1);

        // A check still on its way when the project goes writes nothing back.
        setup.Feeds.Last(f => f.Of.Key == second.Key).Feed.Raise("1", "2", "3");
        await setup.Connections.RemoveProjectAsync(second.Key);
        await setup.Service.WhenIdleAsync();
        var left = await setup.Test.Services.NotificationMemory.GetNotificationsAsync(second.NotificationsKey, "review-requested");
        await Assert.That((left.HasBaseline, left.Seen.Count)).IsEqualTo((false, 0));
        var shown = setup.Shown.Count;

        setup.Connections.AddProject(saved);
        await setup.RaiseAsync(second, "1", "2", "3", "4");
        await Assert.That(setup.Shown.Count).IsEqualTo(shown);
        await setup.RaiseAsync(second, "1", "2", "3", "4", "5");
        await Assert.That(setup.Shown[^1].Item!.Value.Id).IsEqualTo("5");
        await Assert.That(setup.Shown.Count).IsEqualTo(shown + 1);
    }

    [Test]
    public async Task Work_items_of_a_project_that_shows_what_needs_me_are_not_checked_and_start_silent_when_they_are()
    {
        using var two = new TwoProjects();
        using var test = two.Services(follow: ProjectFollow.WhatNeedsMe);
        test.Services.Settings.Update(s => s with { Notifications = new NotificationSettings(true, NotificationKindSettings.Default, NotificationTextMode.Titles) });
        List<(ActiveConnection Of, FakeFeed Feed)> feeds = [];
        using var service = new NotificationService(
            [new NotificationFeed(NotificationKind.ReviewRequested, "home", (of, _, _) =>
            {
                var feed = new FakeFeed();
                feeds.Add((of, feed));
                return feed;
            }) { Area = AccessArea.WorkItems }],
            test.Services,
            new RecordingNavigator());
        service.Start();
        var second = test.Services.Connection.Projects[1];
        await Assert.That(feeds.Single().Of.IsFirst).IsTrue();

        test.Services.Connection.SetFollow(second.Key, ProjectFollow.Everything);
        await Assert.That(feeds.Count).IsEqualTo(2);
        feeds[1].Feed.Raise("1");
        feeds[1].Feed.Raise("1", "2");
        await service.WhenIdleAsync();
        await Assert.That(test.Notifier.Shown.Count).IsEqualTo(1);

        test.Services.Connection.SetFollow(second.Key, ProjectFollow.WhatNeedsMe);
        await service.WhenIdleAsync();
        await Assert.That((feeds[1].Feed.Disposed, feeds[0].Feed.Disposed)).IsEqualTo((true, false));
        await Assert.That((await test.Services.NotificationMemory.GetNotificationsAsync(second.NotificationsKey, "review-requested")).HasBaseline).IsFalse();
    }

    [Test]
    public async Task A_click_on_a_summary_opens_its_own_projects_page()
    {
        using var setup = new Setup();
        using var clicks = await Clicks.ReadyAsync(setup);
        var (first, second) = (setup.Connections.Projects[0], setup.Connections.Projects[1]);

        // Of another project: the page, for that project.
        await Assert.That(clicks.Click($"kind=review-requested&project={second.ProjectId:N}")).IsNull();
        await Assert.That((clicks.Page, clicks.Shown)).IsEqualTo(("pullrequests", "Billing Engine"));

        await Assert.That(clicks.Click($"kind=review-requested&project={first.ProjectId:N}")).IsNull();
        await Assert.That((clicks.Page, clicks.Shown)).IsEqualTo(("pullrequests", "Sample Project"));

        // It is off: My work with that project alone.
        setup.Test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Off: ["pullrequests"]) });
        await Assert.That(clicks.Click($"kind=review-requested&project={second.ProjectId:N}")).IsNull();
        await Assert.That((clicks.Page, clicks.Chosen)).IsEqualTo(("home", "Billing Engine"));
        setup.Test.Services.Settings.Update(s => s with { Pages = null });

        // A kind whose page is My work: also there only its own project.
        await Assert.That(clicks.Click($"kind=my-run-failed&project={first.ProjectId:N}")).IsNull();
        await Assert.That((clicks.Page, clicks.Chosen)).IsEqualTo(("home", "Sample Project"));

        // One of a version before names none: the first project's.
        clicks.GoTo("home");
        await Assert.That(clicks.Click("kind=review-requested")).IsNull();
        await Assert.That((clicks.Page, clicks.Shown)).IsEqualTo(("pullrequests", "Sample Project"));

        // The page and the block that would show it are off: said, and nothing opens.
        clicks.GoTo("sprints");
        setup.Test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Off: ["pullrequests"], BlocksOff: [HomeBlocks.PullRequests]) });
        await Assert.That(clicks.Click($"kind=review-requested&project={second.ProjectId:N}")).Contains("is turned off");
        await Assert.That(clicks.Page).IsEqualTo("sprints");

        await setup.Connections.RemoveProjectAsync(second.Key);
        await Assert.That(clicks.Click($"kind=review-requested&project={second.ProjectId:N}")).IsEqualTo("Cannot open the summary: its project is no longer one the app works with.");
    }

    [Test]
    public async Task An_added_project_is_checked_a_removed_one_stops_and_added_again_it_starts_silent()
    {
        using var setup = new Setup();
        var second = setup.Connections.Projects[1];
        await setup.RaiseAsync(second, "1");

        await setup.Connections.RemoveProjectAsync(second.Key);
        var stopped = setup.Feeds.Single(f => f.Of.Key == second.Key).Feed;
        await Assert.That(stopped.Disposed).IsTrue();
        stopped.Raise("1", "2");
        await setup.Service.WhenIdleAsync();
        await Assert.That(setup.Feeds.Count).IsEqualTo(2);

        var again = setup.Connections.AddProject(TwoProjects.Saved(setup.Two.Second))!;
        await Assert.That(setup.Feeds.Count).IsEqualTo(3);
        await setup.RaiseAsync(again, "1", "2", "3");
        await Assert.That(setup.Shown).IsEmpty();
        await setup.RaiseAsync(again, "1", "2", "3", "4");
        await Assert.That(setup.Shown.Single().Item!.Value.Id).IsEqualTo("4");
    }

    [Test]
    public async Task Refused_in_one_project_a_kind_stops_there_only()
    {
        using var setup = new Setup();
        var (first, second) = (setup.Connections.Projects[0], setup.Connections.Projects[1]);
        await setup.RaiseAsync(first, "1");
        await setup.RaiseAsync(second, "1");

        // What is refused is kept for the first project only.
        setup.Test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused([AccessArea.PullRequests], setup.Test.Time.GetUtcNow()) });
        await setup.Service.WhenIdleAsync();

        await Assert.That(setup.Feeds.Single(f => f.Of == first).Feed.Disposed).IsTrue();
        await Assert.That(setup.Feeds.Single(f => f.Of == second).Feed.Disposed).IsFalse();
        await setup.RaiseAsync(second, "1", "2");
        await Assert.That(setup.Shown.Single().Item!.Value.Project).IsEqualTo(second.ProjectId);
        await Assert.That((await setup.Test.Services.NotificationMemory.GetNotificationsAsync(first.NotificationsKey, "review-requested")).HasBaseline).IsFalse();
    }

    [Test]
    public async Task A_click_opens_the_item_of_its_project_and_an_old_toasts_that_of_the_first()
    {
        using var setup = new Setup();
        using var clicks = await Clicks.ReadyAsync(setup);

        await Assert.That(clicks.Click("kind=review-requested&item=pullrequest:4821")).IsNull();
        await Assert.That(clicks.Opened.Connection).IsSameReferenceAs(setup.Connections.Primary);

        await Assert.That(clicks.Click($"kind=review-requested&item=pullrequest:6101&project={setup.Two.Second.ProjectId:N}")).IsNull();
        await Assert.That(clicks.Opened.Connection).IsSameReferenceAs(setup.Connections.Projects[1]);
    }

    [Test]
    [Arguments("pullrequests", "searchCriteria.reviewerId")]
    [Arguments("home", "/_apis/pipelines/approvals?")]
    public async Task What_a_click_opened_stays_when_a_list_above_it_answers_later(string page, string late)
    {
        using var setup = new Setup();
        var answer = new TaskCompletionSource();
        setup.Two.Fixtures.Capture.Hold = uri => uri.Contains(late, StringComparison.Ordinal) ? answer.Task : Task.CompletedTask;
        using var clicks = new Clicks(setup, page);
        await Wait.UntilAsync(() => clicks.Selected is not null, "the first list to answer");
        var opened = clicks.Selected!.Value;

        // The row chosen by itself is what the click asks for: the detail pane shows it, without a tab.
        var project = opened.Project is { } id ? $"&project={id:N}" : string.Empty;
        await Assert.That(clicks.Click($"kind=review-requested&item={opened.Kind}:{opened.Id}{project}")).IsNull();
        await Assert.That(clicks.Count).IsEqualTo(0);

        answer.SetResult();
        await clicks.WhenIdleAsync();
        await Assert.That(clicks.Selected).IsEqualTo(opened);
        // Another row is first now: it would have been chosen instead.
        await Assert.That(clicks.First).IsNotEqualTo(opened);
    }

    [Test]
    public async Task A_click_of_a_project_that_is_gone_says_so_and_opens_no_other_item_of_that_number()
    {
        using var setup = new Setup();
        using var clicks = await Clicks.ReadyAsync(setup);
        var second = setup.Connections.Projects[1];
        await setup.Connections.RemoveProjectAsync(second.Key);

        const string Gone = "Cannot open pullrequest:4821: its project is no longer one the app works with.";
        await Assert.That(clicks.Click($"kind=review-requested&item=pullrequest:4821&project={second.ProjectId:N}")).IsEqualTo(Gone);
        await Assert.That(clicks.Count).IsEqualTo(0);

        // The first project was changed since the toast was shown: the same.
        var first = setup.Connections.Primary!;
        await setup.Connections.SaveAsync(first.Organization, "invented", second.Project, second.ProjectId, second.Team, second.TeamId, "Alex Example", DefaultFixtures.Me);
        await Assert.That(clicks.Click($"kind=review-requested&item=pullrequest:4821&project={first.ProjectId:N}")).IsEqualTo(Gone);
        await Assert.That(clicks.Count).IsEqualTo(0);
    }

    // The app's window behind the clicks, as at the start.
    private sealed class Clicks : IDisposable
    {
        private readonly MainWindowViewModel _shell;
        private readonly NotificationService _service;
        private readonly NotificationClicks _clicks;

        public Clicks(Setup setup, string page = "pullrequests")
        {
            var builder = new ShellBuilder();
            DevOpsDeck.App.Shell.Features.RegisterAll(builder);
            _shell = new MainWindowViewModel(builder.Registry, setup.Test.Services);
            _shell.Start(page);
            _service = new NotificationService(builder.Registry.NotificationFeeds, setup.Test.Services, _shell);
            _clicks = new NotificationClicks(_service, setup.Test.Log);
            _clicks.Ready();
        }

        /// <summary>Once the page has loaded, as the app opens a click: its automatic choice may be the clicked item before.</summary>
        public static async Task<Clicks> ReadyAsync(Setup setup)
        {
            var clicks = new Clicks(setup);
            await clicks.WhenIdleAsync();
            return clicks;
        }

        public Task WhenIdleAsync() => _shell.WhenIdleAsync();

        public string Page => _shell.CurrentPageKey!;

        /// <summary>The one project My work shows, or null for all.</summary>
        public string? Chosen => (_shell.CurrentPage as MyWorkViewModel)?.Choices.Skip(1).FirstOrDefault(c => c.IsSelected)?.Name;

        /// <summary>The project a page of one project shows.</summary>
        public string? Shown => (_shell.CurrentPage as IPanePage)?.Projects?.Choices.FirstOrDefault(c => c.IsSelected)?.Name;

        public void GoTo(string page) => _shell.NavigateTo(page);

        /// <summary>The item the page's detail pane shows.</summary>
        public ItemRef? Selected => (_shell.CurrentPage as IPanePage)?.Subject?.Ref;

        /// <summary>The first item of the page's list; it is the one selected then.</summary>
        public ItemRef? First
        {
            get
            {
                var page = (IPanePage)_shell.CurrentPage!;
                var now = Selected;
                while (page.MoveSelection(-1) is { } row)
                {
                    var above = Selected;
                    if (above == now)
                    {
                        break;
                    }

                    now = above;
                }

                return now;
            }
        }

        public int Count => _shell.SidePane.Tabs.Count;

        public IItemTab Opened => _shell.SidePane.Tabs[^1].Tab;

        /// <summary>Clicks a toast with these arguments; what the footer says then.</summary>
        public string? Click(string arguments)
        {
            _clicks.Receive(arguments);
            return _shell.Panes.Notice;
        }

        public void Dispose() => _service.Dispose();
    }
}
