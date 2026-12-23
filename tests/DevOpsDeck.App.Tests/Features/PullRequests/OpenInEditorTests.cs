using Avalonia.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Opening a pull request's files from the fixtures' invented clones: orders-api is linked (its main folder on main, a
/// worktree on !4821's source branch), billing-web is not, search-indexer's folder is gone. The editor only records.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class OpenInEditorTests
{
    private const string RetryBudget = "src/Export/RetryBudget.cs";

    private static string Link(string relative) =>
        $"vscode://file/{(OperatingSystem.IsWindows() ? "D:" : "Users/alex")}/src/{relative}";

    private static async Task<PullRequestPanel> SelectAsync(DefaultFixtures fixtures, TestServices test, int id)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Concat(panel.NeedsMyReview).Concat(panel.Other).First(r => r.Id == id);
        await panel.Detail.AllLoaded;
        return panel;
    }

    private static async Task OpenDiffAsync(PullRequestDetailViewModel detail, string path)
    {
        await Assert.That(detail.StartAction(PullRequestActions.OpenFilePrefix + path)).IsTrue();
        await detail.AllLoaded;
    }

    private static async Task OpenInEditorAsync(PullRequestDetailViewModel detail, string action = "open-in-editor")
    {
        await Assert.That(detail.StartAction(action)).IsTrue();
        await detail.EditorStarted;
    }

    [Test]
    public async Task The_diff_names_the_worktree_on_the_source_branch_and_the_same_version()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;

        await OpenDiffAsync(detail, RetryBudget);

        var line = detail.FileDiff.LocalLine!;
        await Assert.That(line.Text).Contains("orders-api-retry, on feature/export-retry.");
        await Assert.That(line.Good).IsEqualTo(CheckoutText.SameVersion);
        await Assert.That(line.IsWarning).IsFalse();
    }

    [Test]
    public async Task Open_in_editor_opens_the_cursors_line_in_that_folder()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, RetryBudget);
        await Assert.That(detail.StartAction(PullRequestActions.LinePrefix + "12")).IsTrue();

        await OpenInEditorAsync(detail);

        await Assert.That(test.Editor.Opened.Single()).IsEqualTo($"would open {Link("orders-api-retry/" + RetryBudget)}:12:1");
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Opening RetryBudget.cs in VS Code.");
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task A_removed_line_opens_at_the_nearest_new_line()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, RetryBudget);
        var layout = detail.FileDiff.Layout!;
        var removed = Enumerable.Range(0, layout.Rows.Count).First(r => layout.PositionsOf(r) is (not null, null));
        await Assert.That(detail.FileDiff.GoToLine(DevOpsDeck.App.Shared.Design.Diff.DiffSide.Left, layout.PositionsOf(removed).Left!.Value.Line)).IsTrue();

        var next = Enumerable.Range(removed, layout.Rows.Count - removed).Select(r => layout.PositionsOf(r).Right).First(p => p is not null)!.Value.Line;

        await Assert.That(detail.FileDiff.EditorLine).IsEqualTo(next);
    }

    [Test]
    public async Task A_row_opens_the_file_at_its_first_line_and_a_missing_one_says_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        var rows = detail.FileTree.Rows.OfType<FileRow>().ToList();

        await detail.OpenFileInEditorAsync(rows.Single(r => r.Name == "RetryBudget.cs"));
        await detail.OpenFileInEditorAsync(rows.Single(r => r.Name == "TenantBudget.cs"));

        await Assert.That(test.Editor.Opened.Single()).IsEqualTo($"would open {Link("orders-api-retry/" + RetryBudget)}:1:1");
        await Assert.That(test.Services.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(test.Services.Actions.LastResult.Message).StartsWith("TenantBudget.cs is not in ");
    }

    [Test]
    public async Task On_another_branch_the_line_and_the_notice_say_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4833);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, "src/Search/Indexer/Part1.cs");

        var line = detail.FileDiff.LocalLine!;
        await OpenInEditorAsync(detail);

        await Assert.That(line.IsWarning).IsTrue();
        await Assert.That(line.Text).Contains("orders-api is on main, not feature/reconciliation-batches.");
        await Assert.That(test.Services.Actions.LastResult!.Message).Contains("is on main, not feature/reconciliation-batches.");
        await Assert.That(test.Editor.Opened.Single()).Contains(Link("orders-api/src/Search/Indexer/Part1.cs"));
    }

    [Test]
    public async Task Without_a_link_there_is_no_line_and_the_first_open_asks_for_one()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4817);
        var detail = panel.Detail;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        await OpenDiffAsync(detail, "1");
        await Assert.That(detail.FileDiff.LocalLine).IsNull();

        await Assert.That(detail.StartAction("open-in-editor")).IsTrue();
        var prompt = test.Services.Checkouts.Prompt;
        await Wait.UntilAsync(() => prompt.IsOpen);

        await Assert.That(prompt.Current!.Title).IsEqualTo("Link a folder to billing-web");
        prompt.Close();
        await detail.EditorStarted;

        await Assert.That(test.Editor.Opened).IsEmpty();
    }

    [Test]
    public async Task Linking_from_the_dialog_opens_the_file()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4817);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, "1");
        var folder = Path.Combine(FixtureCheckouts.Root + Path.DirectorySeparatorChar, "src", "billing-web");
        test.Files.AddFile(Path.Combine(folder, detail.FileDiff.File!.Path.TrimStart('/')), "x");

        await Assert.That(detail.StartAction("open-in-editor")).IsTrue();
        var prompt = test.Services.Checkouts.Prompt;
        await Wait.UntilAsync(() => prompt.IsOpen);

        prompt.Current!.Folder = folder;
        await prompt.Current.WhenIdleAsync();
        prompt.Current.Link();
        await detail.EditorStarted;
        await detail.AllLoaded;

        await Assert.That(test.Editor.Opened.Single()).Contains(Link("billing-web/"));
        await Assert.That(detail.FileDiff.LocalLine).IsNotNull();
    }

    [Test]
    public async Task A_folder_that_is_gone_shows_why_and_asks_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4830);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, "1");

        await Assert.That(detail.FileDiff.LocalLine!.Text).EndsWith("search-indexer no longer exists.");
        await Assert.That(detail.StartAction("open-folder-in-editor")).IsTrue();
        var prompt = test.Services.Checkouts.Prompt;
        await Wait.UntilAsync(() => prompt.IsOpen);

        prompt.Close();
        await detail.EditorStarted;
        await Assert.That(test.Editor.Opened).IsEmpty();
    }

    [Test]
    public async Task The_folder_opens_on_the_branchs_worktree()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);

        await OpenInEditorAsync(panel.Detail, "open-folder-in-editor");

        await Assert.That(test.Editor.Opened.Single()).IsEqualTo($"would open {Link("orders-api-retry")}");
    }

    [Test]
    public async Task A_thread_on_a_file_opens_it_at_its_line()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        detail.ShowTab(PullRequestTab.Comments);
        var thread = detail.Comments.UnresolvedThreads.First(t => t.Thread is { FilePath: "/" + RetryBudget, Anchor.Side: DevOpsDeck.App.Shared.Design.Diff.DiffSide.Right });

        await Assert.That(thread.CanOpenInEditor).IsTrue();
        await detail.OpenThreadInEditorAsync(thread);

        await Assert.That(test.Editor.Opened.Single()).IsEqualTo($"would open {Link("orders-api-retry/" + RetryBudget)}:{thread.Thread.Anchor!.EndLine}:1");
    }

    [Test]
    public async Task Shift_O_is_open_in_editor_and_O_stays_the_browser()
    {
        await Assert.That(PullRequestKeyboard.ActionFor(Key.O, KeyModifiers.Shift)).IsEqualTo(PullRequestActions.OpenInEditor.Name);
        await Assert.That(PullRequestKeyboard.ActionFor(Key.O, KeyModifiers.None)).IsEqualTo(PullRequestActions.Open.Name);
    }

    [Test]
    public async Task Nothing_of_it_is_logged_or_sent()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, RetryBudget);
        await OpenInEditorAsync(detail);

        var log = test.ReadLog();
        foreach (var secret in new[] { "RetryBudget", "orders-api-retry", "feature/export-retry", "/src/" })
        {
            await Assert.That(log).DoesNotContain(secret);
        }

        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    // The worktree on !4821's branch moves to another one, as a switch in another program would.
    private static void SwitchBranch(TestServices test) => test.Files.AddFile(
        Path.Combine(FixtureCheckouts.Folder("{root}/src/orders-api"), ".git", "worktrees", "orders-api-retry", "HEAD"),
        "ref: refs/heads/other\n");

    [Test]
    [Arguments("focus")]
    [Arguments("f5")]
    [Arguments("open")]
    public async Task The_line_is_read_again(string how)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, RetryBudget);
        SwitchBranch(test);

        switch (how)
        {
            case "focus":
                test.Services.Checkouts.Refocus();
                break;
            case "f5":
                detail.RefreshInPane(DevOpsDeck.App.Shared.Lists.SelectionLoad.Mark());
                break;
            default:
                await OpenInEditorAsync(detail);
                break;
        }

        await detail.AllLoaded;

        await Assert.That(detail.FileDiff.LocalLine!.Text).DoesNotContain("orders-api-retry");
    }

    [Test]
    public async Task A_second_open_waits_for_the_first_and_a_failing_launcher_is_said()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, RetryBudget);
        var held = new TaskCompletionSource<EditorResult>();
        test.Editor.Answer = () => held.Task;

        detail.StartAction("open-in-editor");
        var first = detail.EditorStarted;
        await Wait.UntilAsync(() => test.Editor.Opened.Count > 0);

        await OpenInEditorAsync(detail);
        await Assert.That(test.Editor.Opened.Count).IsEqualTo(1);
        held.SetException(new InvalidOperationException("no"));
        await first.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("RetryBudget.cs could not be opened.");
    }

    [Test]
    public async Task A_thread_of_an_older_iteration_says_its_line_may_have_moved()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, RetryBudget);
        var older = detail.Comments.UnresolvedThreads.Concat(detail.Comments.ResolvedThreads)
            .First(t => DiffThreads.OtherIteration(t.Thread, detail.Selected!.Files!.Versions!.IterationId) != 0 && t.Thread.FilePath == "/" + RetryBudget);

        await detail.OpenThreadInEditorAsync(older);

        await Assert.That(test.Services.Actions.LastResult!.Message).EndsWith("The line may have moved.");
    }

    [Test]
    public async Task A_refresh_that_moves_the_source_branch_reads_the_line_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, RetryBudget);
        fixtures.Capture.MapBody = (_, body) => body.Replace("refs/heads/feature/export-retry", "refs/heads/main", StringComparison.Ordinal);

        var parked = await panel.Lists.CreatedSource.ParkedAsync();
        var refreshed = panel.Lists.CreatedSource.ParkedAsync(parked.Number);
        panel.Lists.CreatedSource.RefreshNow();
        await refreshed;
        await detail.AllLoaded;

        await Assert.That(detail.FileDiff.LocalLine!.Text).Contains("orders-api, on main.");
    }

    [Test]
    public async Task Opening_a_file_that_differs_says_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        await OpenDiffAsync(detail, RetryBudget);
        test.Files.AddFile(Path.Combine(FixtureCheckouts.Folder("{root}/src/orders-api-retry"), "src", "Export", "RetryBudget.cs"), "changed");

        await OpenInEditorAsync(detail);

        await Assert.That(test.Services.Actions.LastResult!.Message).EndsWith("It differs from the pull request's version.");
    }

    [Test]
    public async Task A_commits_file_rows_open_as_the_commits()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectAsync(fixtures, test, 4821);
        var detail = panel.Detail;
        detail.ShowTab(PullRequestTab.Commits);
        await detail.AllLoaded;
        await Assert.That(detail.StartAction("open-commit:1")).IsTrue();
        await detail.AllLoaded;

        var row = detail.CommitDiff.FileTree.Rows.OfType<FileRow>().First();

        await Assert.That(row.OpenInEditor).IsSameReferenceAs(detail.OpenCommitFileInEditorCommand);
    }
}
