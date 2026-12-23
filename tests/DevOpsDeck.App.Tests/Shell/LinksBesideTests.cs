using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// Every link of a detail pane opens its item beside (Enter, a click) and in the browser on the browser
/// gestures (Shift+Enter, Ctrl+click); each pane's links are a link cursor in reading order; a link to the selection or to
/// an open tab shows that instead of opening another; and a completed pull request read by id refuses every write.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class LinksBesideTests
{
    [Test]
    public async Task A_pull_request_s_linked_work_items_open_beside_and_in_the_browser_on_shift_enter()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services, opener);
        tab.OnShown();
        await tab.WhenIdleAsync();

        // The Overview's links start with the two checks that link (orders-api CI, the quality gate), then the work items.
        var links = tab.Links!;
        for (var i = 0; i < 3; i++)
        {
            await Assert.That(links.Move(1)).IsTrue();
        }

        await Assert.That(links.OpenCurrent()).IsTrue();
        await Assert.That(links.Move(1)).IsTrue();
        await Assert.That(links.OpenCurrent()).IsTrue();
        await Assert.That(opener.Opened).IsEquivalentTo([new ItemRef("workitem", "4101"), new ItemRef("workitem", "4102")]);

        await Assert.That(links.OpenCurrentInBrowser()).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).EndsWith("/_workitems/edit/4102");
        await Assert.That(opener.Opened.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_pull_request_s_commits_are_links_that_open_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services, opener);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = (PullRequestDetailViewModel)tab.Content;
        detail.ShowTab(PullRequestTab.Commits);
        await detail.AllLoaded;

        // The Commits tab's links are its commits: Enter shows the commit's changes in the pane, Shift+Enter opens its
        // page in the browser.
        var links = tab.Links!;
        await Assert.That(links.Count).IsEqualTo(3);
        await Assert.That(links.Move(1)).IsTrue();
        await Assert.That(detail.CommitRows[0].IsCursor).IsTrue();
        await Assert.That(links.OpenCurrent()).IsTrue();
        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.CommitDiff.Commit!.Id).IsEqualTo(detail.CommitRows[0].Id);
        await detail.AllLoaded;
        detail.CloseCommit();
        links = tab.Links!;
        await Assert.That(links.Move(1)).IsTrue();
        await Assert.That(links.OpenCurrentInBrowser()).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(opener.Opened).IsEmpty();
        var opened = test.Launcher.Opened.Select(u => u.AbsoluteUri).ToList();
        await Assert.That(opened.Count).IsEqualTo(1);
        await Assert.That(opened[0]).EndsWith($"/_git/orders-api/commit/{detail.CommitRows[1].Id}");

        // A click on a row moves the cursor there and shows its changes; its button opens its page; the menu copies the full id.
        detail.OpenCommitCommand.Execute(detail.CommitRows[2]);
        await Assert.That(detail.CommitRows[2].IsCursor).IsTrue();
        await Assert.That(detail.IsCommitOpen).IsTrue();
        await detail.AllLoaded;
        detail.CloseCommit();
        await detail.OpenCommitInBrowserCommand.ExecuteAsync(detail.CommitRows[2]);
        await Assert.That(test.Launcher.Opened.Last().AbsoluteUri).EndsWith($"/commit/{detail.CommitRows[2].Id}");
        await detail.CopyCommitIdCommand.ExecuteAsync(detail.CommitRows[2]);
        await Assert.That(test.Clipboard.Copied.Single()).IsEqualTo(detail.CommitRows[2].Id);
        await Assert.That(detail.CommitRows[2].Id.Length).IsEqualTo(40);
    }

    [Test]
    public async Task A_mention_opens_beside_and_the_browser_command_opens_the_page()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services, opener);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = tab.Detail;
        var workItem = detail.Mentions.Find(MentionKind.WorkItem, 4102)!;
        var pullRequest = detail.Mentions.Find(MentionKind.PullRequest, 4817)!;

        await detail.OpenMentionCommand.ExecuteAsync(workItem);
        await detail.OpenMentionCommand.ExecuteAsync(pullRequest);
        await Assert.That(opener.Opened).IsEquivalentTo([new ItemRef("workitem", "4102"), new ItemRef("pullrequest", "4817")]);

        await detail.OpenMentionInBrowserCommand.ExecuteAsync(pullRequest);
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).EndsWith("/pullrequest/4817");
    }

    [Test]
    public async Task A_work_item_s_parent_is_its_link()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var tab = new WorkItemItemTab(4150, fixtures.Connection, test.Services, opener);
        tab.OnShown();
        await tab.WhenIdleAsync();

        var links = (LinkCursor)tab.Links!;
        await Assert.That(links.Items.Select(i => ((ItemLink)i.Value).Ref)).IsEquivalentTo([new ItemRef("workitem", "4110")]);
        var parent = (ItemLink)links.Items[0].Value;
        await Assert.That(parent.Label).IsEqualTo("User Story 4110");
        await Assert.That(parent.Title).IsEqualTo("Search orders by customer reference");

        links.Move(1);
        links.OpenCurrent();
        await Assert.That(opener.Opened.Single()).IsEqualTo(new ItemRef("workitem", "4110"));
        links.OpenCurrentInBrowser();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).EndsWith("/_workitems/edit/4110");

        // An item without a parent has no link: j/k give the pane's notice.
        using var orphan = new WorkItemItemTab(4114, fixtures.Connection, test.Services, opener);
        orphan.OnShown();
        await orphan.WhenIdleAsync();
        await Assert.That(orphan.Links!.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_pull_request_run_links_its_pull_request_first_and_a_waiting_stage_its_approval()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var prRun = new PipelineRunItemTab(9113, fixtures.Connection, test.Services, opener);
        prRun.OnShown();
        await prRun.WhenIdleAsync();

        var links = (LinkCursor)prRun.Links!;
        await Assert.That(((ItemLinkRow)links.Items[0].Value).Ref).IsEqualTo(new ItemRef("pullrequest", "4821"));
        await Assert.That(links.Items.Skip(1).All(i => i.Value is JobRow or MoreJobsRow)).IsTrue();
        links.Move(1);
        links.OpenCurrent();
        await Assert.That(opener.Opened.Single()).IsEqualTo(new ItemRef("pullrequest", "4821"));
        links.OpenCurrentInBrowser();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).Contains("buildId=9113");

        using var waiting = new PipelineRunItemTab(9132, fixtures.Connection, test.Services, opener);
        waiting.OnShown();
        await waiting.WhenIdleAsync();
        var approval = ((LinkCursor)waiting.Links!).Items.Select(i => i.Value).OfType<ItemLinkRow>().Single();
        await Assert.That(approval.Ref).IsEqualTo(new ItemRef("approval", "5a3c1e00-0000-4000-8000-00000000a132"));
        await Assert.That(approval.Note).StartsWith("waiting at ");
    }

    [Test]
    public async Task An_approval_links_its_run_then_the_newer_run()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130"), fixtures.Connection, test.Services, opener);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();

        var links = (LinkCursor)tab.Links!;
        await Assert.That(links.Items.Select(i => ((ItemLink)i.Value).Ref))
            .IsEquivalentTo([new ItemRef("pipelinerun", "9130"), new ItemRef("pipelinerun", "9132")]);
        links.Move(1);
        links.Move(1);
        links.OpenCurrent();
        await Assert.That(opener.Opened.Single()).IsEqualTo(new ItemRef("pipelinerun", "9132"));
        links.OpenCurrentInBrowser();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).Contains("buildId=9132");
    }

    [Test]
    public async Task A_chain_opens_each_tab_after_the_one_it_came_from_and_esc_goes_back()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(PipelinesFeature.PageKey);
        await shell.WhenIdleAsync();
        await Assert.That(shell.StartAction("select-run:9113")).IsTrue();
        await shell.WhenIdleAsync();
        var page = (PipelinesViewModel)shell.CurrentPage!;
        shell.Panes.Focus(Pane.Detail);

        // The selected run's pull request (its first link) opens beside and takes the focus (j, then Enter).
        await Assert.That(shell.StartAction("next-link")).IsTrue();
        await Assert.That(shell.StartAction("open-link")).IsTrue();
        var pullRequest = (PullRequestItemTab)shell.SidePane.ActiveTab!;
        await Assert.That(pullRequest.Ref).IsEqualTo(new ItemRef("pullrequest", "4821"));
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
        await pullRequest.WhenIdleAsync();

        // Its second work item (after the two checks that link) opens right after it; that item's parent right after that one.
        for (var i = 0; i < 4; i++)
        {
            pullRequest.Links!.Move(1);
        }

        pullRequest.Links!.OpenCurrent();
        var task = (WorkItemItemTab)shell.SidePane.ActiveTab!;
        await Assert.That(task.Ref).IsEqualTo(new ItemRef("workitem", "4102"));
        await task.WhenIdleAsync();
        task.Links!.Move(1);
        task.Links.OpenCurrent();
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("workitem", "4101"));
        await Assert.That(string.Join(",", shell.SidePane.Tabs.Select(t => t.Tab.Ref.ToString())))
            .IsEqualTo("pullrequest:4821,workitem:4102,workitem:4101");
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);

        // A link to a tab already open shows it: no fourth tab.
        task.Links.OpenCurrent();
        await Assert.That(shell.SidePane.Count).IsEqualTo(3);

        // Esc goes back where the focus came from: the detail pane.
        var map = PipelineKeyboard.MapFor(page) with { Side = shell.SidePane.Keys };
        await Assert.That(PaneKeys.Apply(PaneKeys.Route(Pane.Side, Key.Escape, KeyModifiers.None, map), shell.SidePane, out _)).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Detail);
        await shell.WhenIdleAsync();
    }

    [Test]
    public async Task A_link_to_the_selection_focuses_the_detail_pane_instead_of_opening_a_tab()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(PullRequestsFeature.PageKey);
        await shell.WhenIdleAsync();
        await Assert.That(shell.StartAction("select-pull-request:4821")).IsTrue();
        await shell.WhenIdleAsync();

        var run = shell.OpenBeside(new ItemRef("pipelinerun", "9113"))!;
        await run.WhenIdleAsync();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
        run.Links!.Move(1);
        run.Links.OpenCurrent();

        await Assert.That(shell.SidePane.Count).IsEqualTo(1);
        await Assert.That(shell.SidePane.ActiveTab).IsSameReferenceAs(run);
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Detail);
        await shell.WhenIdleAsync();
    }

    [Test]
    public async Task In_a_narrow_window_an_item_opened_by_a_link_shows_on_the_stage_and_the_ninth_closes_the_oldest()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(PipelinesFeature.PageKey);
        await shell.WhenIdleAsync();
        await Assert.That(shell.StartAction("select-run:9113")).IsTrue();
        await shell.WhenIdleAsync();
        shell.SidePane.IsStage = true;
        foreach (var id in new[] { 4101, 4102, 4103, 4110, 4112, 4114, 4124, 4150 })
        {
            shell.OpenBeside(new ItemRef("workitem", id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        shell.Panes.Focus(Pane.Detail);
        await Assert.That(shell.SidePane.ShowsSelection).IsTrue();
        var page = (PipelinesViewModel)shell.CurrentPage!;
        page.Links!.Move(1);
        page.Links.OpenCurrent();

        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("pullrequest", "4821"));
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(shell.SidePane.ShowsSelection).IsFalse();
        await Assert.That(shell.SidePane.Count).IsEqualTo(SidePaneViewModel.MaxTabs);
        await Assert.That(shell.SidePane.Tabs.Any(t => t.Tab.Ref == new ItemRef("workitem", "4101"))).IsFalse();
        await Assert.That(shell.Panes.Notice).StartsWith("Closed Work item 4101: at most 8 tabs stay open beside");
        await shell.WhenIdleAsync();
    }

    [Test]
    public async Task A_completed_pull_request_shows_its_status_and_refuses_every_write_with_a_reason()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4760, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = tab.Detail;

        await Assert.That(detail.Selected!.Summary[0].Text).IsEqualTo("Completed");
        foreach (var action in new[]
        {
            detail.ApproveAction, detail.ApproveWithSuggestionsAction, detail.WaitForAuthorAction, detail.RejectAction,
            detail.ResetVoteAction, detail.SetAutoCompleteAction, detail.PublishAction, detail.MarkAsDraftAction,
            detail.NewCommentAction,
        })
        {
            await Assert.That(action.CanRun).IsFalse();
        }

        await Assert.That(detail.ApproveAction.UnavailableReason).IsEqualTo("!4760 is completed; nothing more can be sent to it.");
        await Assert.That(detail.NewCommentAction.UnavailableReason).Contains("completed");
        await Assert.That(detail.OpenAction.CanRun).IsTrue();
        await Assert.That(detail.CopyIdAction.CanRun).IsTrue();

        // Thread writes and a comment on a line, on any closed pull request.
        using var active = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        active.OnShown();
        await active.WhenIdleAsync();
        var thread = active.Detail.Selected!.Threads!.First(t => t.IsUnresolved);
        var abandoned = active.Detail.Selected.Snapshot! with { State = PullRequestState.Abandoned };
        var subject = new ThreadSubject(abandoned, thread);
        await Assert.That(ReplyToThread.Check(subject).Reason).IsEqualTo(PullRequestRules.AbandonedReason);
        await Assert.That(ResolveThread.Check(subject).CanRun).IsFalse();
        await Assert.That(ReactivateThread.Check(subject).CanRun).IsFalse();
        await Assert.That(CancelAutoComplete.Check(abandoned).CanRun).IsFalse();
        await Assert.That(active.Detail.ApproveAction.CanRun).IsTrue();
    }

    private static FeatureRegistry Registry()
    {
        var shell = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(shell);
        return shell.Registry;
    }

    private sealed class RecordingOpener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }
}
