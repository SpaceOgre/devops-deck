using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features;

/// <summary>
/// Items of a project that is not the first one, opened in the window: read and written through their own project's
/// connection, told apart from the first one's of the same number, and closed when their project is removed.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SecondProjectItemsTests
{
    // The default fixtures' project, which stands second here.
    private const string Second = "/Sample%20Project/";
    private const string SecondId = "/5a3c1e00-0000-4000-8000-000000000101/";

    private static readonly string[] _writes = ["new-comment", "approve", "state:Closed"];
    private static readonly string[] _changes = ["nothing", "another first", "removed", "removed after another first"];

    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            Test = Two.Services(defaultIsSecond: true);
            var builder = new ShellBuilder();
            DevOpsDeck.App.Shell.Features.RegisterAll(builder);
            Registry = builder.Registry;
            Shell = new MainWindowViewModel(builder.Registry, Test.Services);
            Shell.Start("pullrequests");
        }

        public TwoProjects Two { get; } = new();

        public TestServices Test { get; }

        public FeatureRegistry Registry { get; }

        public MainWindowViewModel Shell { get; }

        public ConnectionService Service => Test.Services.Connection;

        public ActiveConnection Other => Service.Projects[1];

        public async Task<IItemTab?> OpenAsync(ItemRef item)
        {
            var tab = Shell.OpenBeside(item);
            await SettleAsync();
            return tab;
        }

        public async Task SettleAsync()
        {
            await Shell.WhenIdleAsync();
            await Test.Sync.WhenSettledAsync();
        }

        /// <summary>The writes sent, to either project.</summary>
        public List<(string Method, string Uri)> Writes =>
            [.. Two.Fixtures.Capture.Sent.Concat(Two.SecondCapture.Sent).Where(s => s.Method is "PATCH" or "PUT" || (s.Method == "POST" && s.Uri.Contains("/threads", StringComparison.Ordinal)))];

        public void Dispose()
        {
            Test.Dispose();
            Two.Dispose();
        }
    }

    [Test]
    [MethodDataSource(nameof(WriteCases))]
    public async Task A_write_goes_to_the_project_of_its_item_whatever_changes_while_the_dialog_is_open(string write, string change)
    {
        using var setup = new Setup();
        await setup.SettleAsync();
        var other = setup.Other;
        var tab = await setup.OpenAsync(write.StartsWith("state", StringComparison.Ordinal) ? WorkItemItemTab.RefOf(4114, other.ItemProject) : PullRequestItemTab.RefOf(4821, other.ItemProject));
        var actions = setup.Test.Services.Actions;

        await Assert.That(tab!.Connection).IsSameReferenceAs(other);
        await Assert.That(tab.StartAction(write)).IsTrue();
        await Assert.That((await actions.WhenConfirmingAsync()).Connection).IsSameReferenceAs(other);
        await Assert.That(actions.Pending!.ShownProject).IsEqualTo("Project: Sample Project");
        actions.Comment = write == "new-comment" ? "Looks good to me" : string.Empty;
        await Assert.That(setup.Writes).IsEmpty();
        switch (change)
        {
            case "another first" or "removed after another first":
                var now = setup.Service.Primary!;
                await setup.Service.SaveAsync(now.Organization, "another-token", "A third project", Guid.Parse("5a3c1e00-0000-4000-8000-000000000903"), "Team", now.TeamId, "Alex Example", DefaultFixtures.Me);
                await Assert.That(setup.Service.Primary!.Project).IsEqualTo("A third project");
                if (change != "another first")
                {
                    await Assert.That(await setup.Service.RemoveProjectAsync(other.Key)).IsNull();
                }

                break;
            case "removed":
                await Assert.That(await setup.Service.RemoveProjectAsync(other.Key)).IsNull();
                break;
            default:
                break;
        }

        if (change.StartsWith("removed", StringComparison.Ordinal))
        {
            await Assert.That(actions.IsConfirming).IsFalse();
            await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.Cancelled);
            await Assert.That(actions.LastResult).IsNotNull();
            await Assert.That(setup.Writes).IsEmpty();

            // Nor when a request made before comes to the pipeline after.
            var late = ActionRequest.ForQuestion("Late?", "Late.", "Late", "Send") with { IsQuestion = false, Connection = other };
            var sending = actions.RunAsync(late);
            actions.Confirm();
            await Assert.That(actions.CanConfirm).IsFalse();
            actions.Cancel();
            await sending;
            return;
        }

        await Assert.That(actions.CanConfirm).IsTrue();
        actions.Confirm();
        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(setup.Writes.Count).IsEqualTo(1);

        // A work item's address names no project, as its number is the organisation's: it is the item's own.
        var uri = setup.Writes.Single().Uri;
        await Assert.That(uri.Contains(Second, StringComparison.Ordinal) || uri.Contains(SecondId, StringComparison.Ordinal) || uri.Contains("/_apis/wit/workitems/4114?", StringComparison.Ordinal)).IsTrue();
        await Assert.That(setup.Two.SecondCapture.Sent.Where(s => s.Method is "PATCH" or "PUT")).IsEmpty();
    }

    [Test]
    public async Task An_undo_goes_to_the_items_project_and_not_to_one_that_was_removed()
    {
        using var setup = new Setup();
        var tab = await setup.OpenAsync(WorkItemItemTab.RefOf(4114, setup.Other.ItemProject));
        var actions = setup.Test.Services.Actions;
        await Assert.That(tab!.StartAction("next-state")).IsTrue();
        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(setup.Writes.Count).IsEqualTo(1);

        await setup.Service.RemoveProjectAsync(setup.Other.Key);
        actions.PendingUndo!.Run();

        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(actions.LastResult!.Message).IsEqualTo("Sample Project is no longer one of the projects the app works with. Nothing was sent.");
        await Assert.That(setup.Writes.Count).IsEqualTo(1);
    }

    [Test]
    public async Task What_a_write_shows_of_the_token_is_kept_for_the_project_it_was_sent_to()
    {
        using var setup = new Setup();
        var tab = await setup.OpenAsync(WorkItemItemTab.RefOf(4114, setup.Other.ItemProject));
        await Assert.That(tab!.StartAction("next-state")).IsTrue();
        await setup.Test.Services.Actions.LastRun;
        await setup.Service.TokenAccess.Saved;

        await Assert.That(await setup.Service.TokenAccess.ReadWritesAsync()).IsEmpty();
        var kept = await setup.Test.Snapshots.GetAsync(setup.Other.CacheKey, TokenAccess.SourceKey, TokenAccessJsonContext.Default.TokenWrites);
        await Assert.That(kept!.Value.Writes.Single().Project).Contains("5a3c1e00-0000-4000-8000-000000000101");
    }

    public static IEnumerable<(string Write, string Change)> WriteCases() =>
        _writes.SelectMany(write => _changes.Select(change => (write, change)));

    [Test]
    public async Task A_comment_being_written_when_its_project_is_removed_is_kept_as_a_draft()
    {
        using var setup = new Setup();
        var tab = await setup.OpenAsync(PullRequestItemTab.RefOf(4821, setup.Other.ItemProject));
        await Assert.That(tab!.StartAction("new-comment")).IsTrue();
        await setup.Test.Services.Actions.WhenConfirmingAsync();
        setup.Test.Services.Actions.Comment = "Half a thought";

        await setup.Service.RemoveProjectAsync(setup.Other.Key);
        await Assert.That(setup.Test.Services.Actions.IsConfirming).IsFalse();
        await setup.Test.Services.Actions.LastRun;

        await Assert.That(setup.Test.Services.CommentDrafts.For(setup.Service.Primary!.CacheKey).All.Single().Text).IsEqualTo("Half a thought");
        await Assert.That(setup.Test.Services.Actions.LastResult!.Succeeded).IsTrue();
    }

    [Test]
    public async Task A_text_no_draft_can_hold_stays_in_its_dialog_which_sends_nothing()
    {
        using var setup = new Setup();
        var tab = await setup.OpenAsync(WorkItemItemTab.RefOf(4114, setup.Other.ItemProject));
        var actions = setup.Test.Services.Actions;
        await Assert.That(tab!.StartAction(WorkItemActions.NewComment.Name)).IsTrue();
        await actions.WhenConfirmingAsync();
        actions.Comment = "Half a thought";
        var before = setup.Writes.Count;

        await setup.Service.RemoveProjectAsync(setup.Other.Key);

        await Assert.That(actions.IsConfirming).IsTrue();
        await Assert.That(actions.Comment).IsEqualTo("Half a thought");
        await Assert.That(actions.CanConfirm).IsFalse();
        await Assert.That(actions.PendingWarning!).StartsWith("Sample Project is no longer one of the projects the app works with.");
        actions.Cancel();
        await actions.LastRun;
        await Assert.That(setup.Writes.Count).IsEqualTo(before);
    }

    [Test]
    public async Task An_item_is_read_through_its_own_project_and_told_apart_from_the_first_ones_of_that_number()
    {
        using var setup = new Setup();
        await setup.SettleAsync();
        var asked = setup.Two.SecondCapture.Sent.Count;

        var own = await setup.OpenAsync(PullRequestItemTab.RefOf(4821, setup.Other.ItemProject));

        await Assert.That(own!.ErrorText).IsNull();
        await Assert.That(own.Title).IsNotEmpty();
        await Assert.That(setup.Two.SecondCapture.Sent.Skip(asked).Where(s => s.Uri.Contains("/pullrequests/4821", StringComparison.OrdinalIgnoreCase))).IsEmpty();

        // The same number without a project is the first one's: a tab of its own, asked there and nowhere else.
        var mine = setup.Two.Fixtures.Capture.Sent.Count;
        var first = await setup.OpenAsync(PullRequestItemTab.RefOf(4821));
        await Assert.That(first).IsNotSameReferenceAs(own);
        await Assert.That(first!.Connection).IsSameReferenceAs(setup.Service.Primary);
        await Assert.That(setup.Two.Fixtures.Capture.Sent.Skip(mine).Where(s => s.Uri.Contains("4821", StringComparison.Ordinal))).IsEmpty();

        // Opened again, each is found.
        await Assert.That(await setup.OpenAsync(PullRequestItemTab.RefOf(4821, setup.Other.ItemProject))).IsSameReferenceAs(own);
        await Assert.That(await setup.OpenAsync(PullRequestItemTab.RefOf(4821) with { Project = setup.Service.Primary!.ProjectId })).IsSameReferenceAs(first);
        await Assert.That(setup.Shell.SidePane.Tabs.Count).IsEqualTo(2);
    }

    [Test]
    public async Task What_an_items_pane_links_to_opens_in_its_project()
    {
        using var setup = new Setup();
        var tab = (WorkItemItemTab)(await setup.OpenAsync(WorkItemItemTab.RefOf(4110, setup.Other.ItemProject)))!;
        await tab.WhenIdleAsync();

        foreach (var link in tab.Detail.Links.Items.ToList())
        {
            var before = setup.Shell.SidePane.Tabs.Count;
            await tab.Detail.Links.OpenAsync(link);
            await setup.SettleAsync();
            await Assert.That(setup.Shell.SidePane.Tabs.Count).IsEqualTo(Math.Min(before + 1, SidePaneViewModel.MaxTabs));
        }

        await Assert.That(setup.Shell.SidePane.Tabs.Count).IsGreaterThan(2);
        await Assert.That(setup.Shell.SidePane.Tabs.All(t => ReferenceEquals(t.Tab.Connection, setup.Other))).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_removed_projects_tabs_close_and_read_nothing_more_and_the_first_ones_stay(bool inMain)
    {
        using var setup = new Setup();
        var first = await setup.OpenAsync(PullRequestItemTab.RefOf(6101));
        var run = await setup.OpenAsync(PipelineRunItemTab.RefOf(9120, setup.Other.ItemProject));
        var gone = await setup.OpenAsync(PullRequestItemTab.RefOf(4821, setup.Other.ItemProject));
        await Assert.That(new[] { first!.ErrorText, run!.ErrorText, gone!.ErrorText }.All(e => e is null)).IsTrue();
        if (inMain)
        {
            await Assert.That(setup.Shell.SidePane.Main.Move(setup.Shell.SidePane.Tabs.Single(t => t.Tab == gone))).IsTrue();
        }

        var project = setup.Other;
        await Assert.That(await setup.Service.RemoveProjectAsync(project.Key)).IsNull();
        await setup.SettleAsync();
        var asked = setup.Two.Fixtures.Capture.Sent.Count;

        await Assert.That(setup.Shell.SidePane.Main.IsShown).IsFalse();
        await Assert.That(setup.Shell.SidePane.Tabs.Select(t => t.Tab)).IsEquivalentTo([first]);
        await Assert.That(setup.Shell.BuildCommands().Where(c => c.Item is { Project: not null })).IsEmpty();
        setup.Test.Time.Advance(TimeSpan.FromMinutes(10));
        setup.Shell.Refresh();
        await setup.SettleAsync();
        await Assert.That(setup.Two.Fixtures.Capture.Sent.Skip(asked).Where(s => s.Uri.Contains(Second, StringComparison.Ordinal) || s.Uri.Contains(SecondId, StringComparison.Ordinal))).IsEmpty();

        // Named again, it is not opened in the first project instead.
        await Assert.That(setup.Shell.OpenBeside(PullRequestItemTab.RefOf(4821, project.ProjectId))).IsNull();
        await Assert.That(setup.Shell.Panes.Notice).IsEqualTo("Cannot open pullrequest:4821: its project is no longer one the app works with.");
    }

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821", true)]
    [Arguments("https://dev.azure.com/fabrikam-sample/5a3c1e00-0000-4000-8000-000000000101/_git/orders-api/pullrequest/4821", true)]
    [Arguments("https://dev.azure.com/fabrikam-sample/sample%20project/_workitems/edit/4114", true)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120", true)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Third%20Project/_git/orders-api/pullrequest/4821", false)]
    [Arguments("https://dev.azure.com/another-sample/Sample%20Project/_git/orders-api/pullrequest/4821", false)]
    [Arguments("https://dev.azure.com.example.test/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821", false)]
    [Arguments("https://user:pw@dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821", false)]
    [Arguments("http://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821", false)]
    public async Task An_address_opens_an_item_only_of_a_project_the_app_works_with(string address, bool opens)
    {
        using var setup = new Setup();
        await setup.SettleAsync();
        var items = new PaletteItems(setup.Registry, new FeatureContext(setup.Test.Services, setup.Shell));

        var pasted = items.Recognise(address).Single();
        await Assert.That(pasted.IsItem).IsEqualTo(opens);
        await Assert.That(WorkItemTextLinks.ItemOf(setup.Service.Primary!, new Uri(address))).IsEqualTo(opens ? pasted.Ref : null);
        var check = CheckLinks.Of(new CheckRow("status", StatusKind.Running, "running") { TargetUrl = address }, setup.Service.Primary!);
        await Assert.That(check?.Run?.Project).IsEqualTo(opens && address.Contains("buildId", StringComparison.Ordinal) ? setup.Other.ProjectId : null);
        if (!opens)
        {
            await Assert.That(items.Open(pasted, inBrowser: false)).IsTrue();
            await Assert.That(setup.Shell.SidePane.Tabs).IsEmpty();
            await Assert.That(setup.Test.Launcher.Opened.Single()).IsEqualTo(new Uri(address));
            return;
        }

        await Assert.That(pasted.Ref!.Value.Project).IsEqualTo(setup.Other.ProjectId);
        await Assert.That((await items.PeekAsync(pasted, CancellationToken.None)).Peek.Title).IsNotEmpty();
        await Assert.That(items.Open(pasted, inBrowser: false)).IsTrue();
        await Assert.That(setup.Shell.SidePane.Tabs.Single().Tab.Connection).IsSameReferenceAs(setup.Other);

        // From the second project a page of the first one opens in the first: its item names no project.
        var back = ItemAddresses.Parse(setup.Other, new Uri(address.Replace("Sample%20Project", "Billing%20Engine", StringComparison.OrdinalIgnoreCase)));
        await Assert.That(back!.Value.Of).IsSameReferenceAs(address.Contains(SecondId, StringComparison.Ordinal) ? setup.Other : setup.Service.Primary);
    }
}
