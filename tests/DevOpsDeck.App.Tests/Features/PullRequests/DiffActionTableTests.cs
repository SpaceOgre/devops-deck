using System.Globalization;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// What every action of a pull request that has to do with files, diffs and commits answers and does, in the five places a
/// diff or its files can be: the Files tab, a file's diff, the diff on the full page, a commit's files and a commit's
/// file's diff. The Files tab and a commit share <see cref="DiffFiles"/>; where they differ on purpose, the table says so.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DiffActionTableTests
{
    private static IEnumerable<string> Names()
    {
        IEnumerable<ActionDescriptor> actions =
        [
            .. PullRequestActions.DiffActions, .. PullRequestActions.FileTreeActions, .. PullRequestActions.CommitDiffActions,
            .. PullRequestActions.ThreadActions, PullRequestActions.NewComment, PullRequestActions.ExpandThread, PullRequestActions.Open,
            PullRequestActions.ShowInDiff, PullRequestActions.ShowCommit, PullRequestActions.CloseCommit, PullRequestActions.OpenCommitInBrowser,
        ];
        return actions.Select(a => a.Name).Distinct().Concat(
        [
            PullRequestActions.NextThread, PullRequestActions.PreviousThread,
            PullRequestActions.OpenFilePrefix + "2", PullRequestActions.OpenFilePrefix + "99", PullRequestActions.OpenFilePrefix,
            PullRequestActions.OpenFilePrefix + "src/Export/RetryBudget.cs", PullRequestActions.OpenFilePrefix + "/none.cs",
            PullRequestActions.LinePrefix + "5", PullRequestActions.LinePrefix + "left:5", PullRequestActions.LinePrefix + "x",
            PullRequestActions.DiffModePrefix + "unified", PullRequestActions.DiffModePrefix + "side-by-side", PullRequestActions.DiffModePrefix + "x",
            PullRequestActions.FilesFilterPrefix + "retry", PullRequestActions.FilesFilterPrefix,
            PullRequestActions.HideViewedPrefix + "on", PullRequestActions.HideViewedPrefix + "x",
            PullRequestActions.FindPrefix + "retry", PullRequestActions.WordPrefix + "budget",
            PullRequestActions.OpenCommitPrefix + "2", PullRequestActions.OpenCommitPrefix + "99",
            PullRequestTabs.ActionName(PullRequestTab.Overview),
        ]);
    }

    // 13 to 25 s a place on a quiet machine: an action that does something changes its pane, so the next one gets a new pane
    // with its own pull request, files and diff read again (15 to 39 a place).
    [Test]
    [Arguments("files")]
    [Arguments("diff")]
    [Arguments("full page")]
    [Arguments("commit files")]
    [Arguments("commit diff")]
    public async Task Every_action_answers_and_does_what_the_table_says(string place)
    {
        var expected = ExpectedAt(place);
        var wrong = new List<string>();
        Pane? pane = null;
        try
        {
            foreach (var name in Names())
            {
                pane ??= await Pane.OpenAsync(place);
                var got = await pane.TryAsync(name);
                if (!expected.Remove(name, out var row) || row != got)
                {
                    wrong.Add($"{name}\n  {place}: {got}\n  but the table says: {row}");
                }

                // An action not handled left the pane as it was: the next one can have it.
                if (got != "no")
                {
                    pane.Dispose();
                    pane = null;
                }
            }
        }
        finally
        {
            pane?.Dispose();
        }

        await Assert.That(string.Join('\n', wrong)).IsEmpty();
        await Assert.That(expected.Keys).IsEmpty();
    }

    // What follows these prefixes is read in DiffFiles, for both places; other code only puts a name together (a "+" after it).
    [Test]
    [Arguments(nameof(PullRequestActions.OpenFilePrefix))]
    [Arguments(nameof(PullRequestActions.LinePrefix))]
    [Arguments(nameof(PullRequestActions.DiffModePrefix))]
    [Arguments(nameof(PullRequestActions.FilesFilterPrefix))]
    public async Task What_follows_a_prefix_is_read_in_one_file(string prefix)
    {
        var reading = AppSources.Folders()
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(folder, "Features"), "*.cs", SearchOption.AllDirectories))
            .Where(file => File.ReadAllText(file).Replace($"PullRequestActions.{prefix} +", string.Empty, StringComparison.Ordinal)
                .Contains($"PullRequestActions.{prefix}", StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file)!);

        await Assert.That(reading).IsEquivalentTo(["DiffFiles.cs"]);
    }

    private static Dictionary<string, string> ExpectedAt(string place)
    {
        var rows = new Dictionary<string, string>();
        var name = string.Empty;
        foreach (var line in Expected.ReplaceLineEndings("\n").Split('\n'))
        {
            if (!line.StartsWith(' '))
            {
                name = line;
            }
            else if (line.IndexOf(": ", StringComparison.Ordinal) is var colon
                && line[..colon].Trim() is var places
                && (places == "all" || places.Split(", ").Contains(place)))
            {
                rows.Add(name, line[(colon + 2)..]);
            }
        }

        return rows;
    }

    // A pull request pane of its own, brought to one of the places.
    private sealed class Pane : IDisposable
    {
        private readonly DefaultFixtures _fixtures = new();
        private readonly TestServices _test;
        private readonly PullRequestPanel _panel;

        private Pane()
        {
            _test = _fixtures.Services();
            _panel = new PullRequestPanel(_fixtures.Connection, _test.Services, showOther: false);
        }

        private PullRequestDetailViewModel Detail => _panel.Detail;

        public static async Task<Pane> OpenAsync(string place)
        {
            var pane = new Pane();
            await pane._panel.WhenLoadedAsync();
            var detail = pane.Detail;
            detail.PaneWidth = 1400;
            detail.Selected = pane._panel.CreatedByMe.Single(r => r.Id == 4821);
            detail.ShowTab(PullRequestTab.Files);
            await detail.AllLoaded;
            if (place.StartsWith("commit", StringComparison.Ordinal))
            {
                await pane.StartAsync(PullRequestActions.OpenCommitPrefix + "1");
            }

            if (place is "diff" or "full page" or "commit diff")
            {
                await pane.StartAsync(PullRequestActions.OpenFilePrefix + detail.ShownFileTree.FileRows.Count.ToString(CultureInfo.InvariantCulture));
            }

            if (place == "full page")
            {
                await pane.StartAsync(PullRequestActions.FullPageDiff.Name);
            }

            return pane;
        }

        // Starts the action, and says the answer and what is different after it.
        public async Task<string> TryAsync(string name)
        {
            var was = State();
            var answer = Detail.StartAction(name);
            await Detail.AllLoaded;
            var changed = State().Where(now => was[now.Key] != now.Value).Select(now => $"{now.Key}={now.Value}").ToList();
            return (answer ? "yes" : "no") + (changed.Count == 0 ? string.Empty : " " + string.Join(", ", changed));
        }

        public void Dispose()
        {
            _panel.Dispose();
            _test.Dispose();
            _fixtures.Dispose();
        }

        private async Task StartAsync(string name)
        {
            await Assert.That(Detail.StartAction(name)).IsTrue();
            await Detail.AllLoaded;
        }

        private Dictionary<string, string> State()
        {
            var detail = Detail;
            var options = _test.Services.Settings.Current.DiffOptions;
            return new()
            {
                ["tab"] = detail.Tab.ToString(),
                ["file"] = File(detail.IsDiffOpen, detail.FileDiff),
                ["full"] = detail.IsFullPageDiff.ToString(),
                ["commit"] = detail.IsCommitOpen ? detail.CommitDiff.ShortId : "-",
                ["cfile"] = File(detail.IsCommitDiffOpen, detail.CommitDiff.FileDiff),
                ["at"] = Tree(detail.FileTree),
                ["cat"] = Tree(detail.CommitDiff.FileTree),
                ["diff"] = Diff(detail.FileDiff),
                ["cdiff"] = Diff(detail.CommitDiff.FileDiff),
                ["saved"] = $"{options.Mode}/{options.WholeFile}/{options.FileTree}",
                ["tree"] = $"{detail.IsFileTreeShown}/{detail.IsFileTreeFocused}",
                ["thread"] = detail.Comments.SelectedThread?.Id.ToString(CultureInfo.InvariantCulture) ?? "-",
                ["dialog"] = _test.Services.Actions.Pending?.Title ?? "-",
                ["opened"] = string.Join(' ', _test.Launcher.Opened.Select(u => u.PathAndQuery)),
                ["copied"] = string.Join(' ', _test.Clipboard.Copied),
            };

            static string File(bool isOpen, FileDiffViewModel diff) => isOpen ? diff.PositionText ?? "?" : "-";

            static string Tree(FileTreeViewModel tree) => $"{tree.Current?.Key} of {tree.Rows.Count}/{tree.FilterText}/{tree.HideViewed}/{tree.ViewedCount}";

            static string Diff(FileDiffViewModel diff) =>
                $"{diff.Mode}/{diff.WholeFile}/{diff.Layout?.Rows.Count}/{diff.CursorSide}{diff.CursorRow}/{diff.Find.IsFindOpen}/{diff.Find.FindText}/{diff.Find.CurrentFind}";
        }
    }

    // One block per action: the places, the answer, and what is different after it.
    private const string Expected = """
        comment-on-line
          files, commit files, commit diff: no
          diff, full page: yes dialog=Comment on web/src/export/retryBudget.ts, line 2?
        next-change
          files, commit files: no
          diff, full page, commit diff: yes
        previous-change
          files, commit files: no
          diff, full page: yes diff=Unified/False/19/11/False//-1
          commit diff: yes
        next-file
          files: yes file=1 of 9, at=f:/deploy/export-worker.yaml of 15//False/0, diff=Unified/False/12/2/False//-1
          diff, full page, commit diff: no
          commit files: yes cfile=2 of 5, cat=f:/src/Export/Options/ExportRetryOptions.cs of 8//False/0, cdiff=Unified/False/14/0/False//-1
        previous-file
          files: yes file=9 of 9, at=f:/web/src/export/retryBudget.ts of 15//False/0, diff=Unified/False/19/1/False//-1
          diff, full page: yes file=8 of 9, at=f:/src/Export/TenantBudget.cs of 15//False/0, diff=Unified/False/43/0/False//-1, thread=15
          commit files: no
          commit diff: yes cfile=4 of 5, cat=f:/src/Export/RetryPolicy.cs of 8//False/0, cdiff=Unified/False/14/0/False//-1
        next-unresolved-file
          files, diff, full page: yes file=6 of 9, at=f:/src/Export/RetryBudget.cs of 15//False/0, diff=Unified/False/74/1/False//-1, thread=11
          commit files, commit diff: no
        full-page-diff
          files, commit files, commit diff: no
          diff: yes full=True
          full page: yes full=False
        toggle-resolved
          files, commit files, commit diff: no
          diff, full page: yes
        toggle-diff-mode
          files, commit files: no
          diff, full page: yes diff=SideBySide/False/16/Right1/False//-1, saved=SideBySide/False/Shown
          commit diff: yes cdiff=SideBySide/False/43/Right0/False//-1, saved=SideBySide/False/Shown
        toggle-whole-file
          files, commit files: no
          diff, full page: yes diff=Unified/True/19/1/False//-1, saved=Unified/True/Shown
          commit diff: yes cdiff=Unified/True/43/0/False//-1, saved=Unified/True/Shown
        find-in-file
          files, commit files: no
          diff, full page: yes diff=Unified/False/19/1/True//-1
          commit diff: yes cdiff=Unified/False/43/0/True//-1
        find-next
          files, commit files: no
          diff, full page: yes diff=Unified/False/19/1/True//-1
          commit diff: yes cdiff=Unified/False/43/0/True//-1
        find-previous
          files, commit files: no
          diff, full page: yes diff=Unified/False/19/1/True//-1
          commit diff: yes cdiff=Unified/False/43/0/True//-1
        next-word
          all: no
        previous-word
          all: no
        expand-all
          files, commit files: no
          diff, full page, commit diff: yes
        copy-path
          files, commit files: no
          diff, full page: yes copied=web/src/export/retryBudget.ts
          commit diff: yes copied=src/Export/TenantBudget.cs
        open-file-in-browser
          files, commit files: no
          diff, full page: yes opened=/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821?_a=files&path=%2Fweb%2Fsrc%2Fexport%2FretryBudget.ts
          commit diff: yes opened=/fabrikam-sample/Sample%20Project/_git/orders-api/commit/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8?path=%2Fsrc%2FExport%2FTenantBudget.cs
        close-diff
          files: no
          diff: yes file=-
          full page: yes full=False
          commit files: yes commit=-
          commit diff: yes cfile=-
        toggle-viewed
          files, commit files, commit diff: no
          diff, full page: yes at=f:/web/src/export/retryBudget.ts of 15//False/1
        next-unviewed-file
          files, diff, full page: yes file=1 of 9, at=f:/deploy/export-worker.yaml of 15//False/0, diff=Unified/False/12/2/False//-1
          commit files, commit diff: no
        toggle-file-tree
          files, commit files: no
          diff, full page, commit diff: yes saved=Unified/False/Hidden, tree=False/False
        focus-file-tree
          files, commit files: no
          diff, full page, commit diff: yes tree=True/True
        expand-all-files
          all: yes
        collapse-all-files
          files: yes at= of 4//False/0
          diff, full page: yes at=f:/web/src/export/retryBudget.ts of 5//False/0
          commit files: yes cat=d:docs/images of 2//False/0
          commit diff: yes cat=f:/src/Export/TenantBudget.cs of 6//False/0
        reply
          files: yes tab=Comments, dialog=Reply to Ivo Sample's thread on src/Export/RetryBudget.cs, line 38 (!4821)?
          diff, full page, commit files, commit diff: no
        resolve-thread
          files: yes tab=Comments
          diff, full page, commit files, commit diff: no
        reactivate-thread
          files: yes tab=Comments
          diff, full page, commit files, commit diff: no
        new-comment
          files: yes tab=Comments, dialog=Comment on !4821?
          diff, full page: yes dialog=Comment on web/src/export/retryBudget.ts, line 2?
          commit files, commit diff: no
        expand-thread
          files: yes tab=Comments
          diff, full page, commit files, commit diff: no
        open
          files: yes opened=/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821
          diff, full page: yes opened=/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821?_a=files&path=%2Fweb%2Fsrc%2Fexport%2FretryBudget.ts
          commit files: yes opened=/fabrikam-sample/Sample%20Project/_git/orders-api/commit/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8
          commit diff: yes opened=/fabrikam-sample/Sample%20Project/_git/orders-api/commit/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8?path=%2Fsrc%2FExport%2FTenantBudget.cs
        show-in-diff
          files, diff, full page: yes file=6 of 9, at=f:/src/Export/RetryBudget.cs of 15//False/0, diff=Unified/False/74/61/False//-1
          commit files, commit diff: no
        show-commit
          all: no
        close-commit
          files, diff, full page: no
          commit files: yes commit=-
          commit diff: yes commit=-, cfile=-
        open-commit-in-browser
          files, diff, full page: no
          commit files, commit diff: yes opened=/fabrikam-sample/Sample%20Project/_git/orders-api/commit/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8
        next-thread
          files: yes tab=Comments
          diff, full page, commit files, commit diff: no
        previous-thread
          files: yes tab=Comments
          diff, full page, commit files, commit diff: no
        open-file:2
          files: yes file=2 of 9, at=f:/docs/images/retry-budget-states.png of 15//False/0
          diff, full page: yes file=2 of 9, at=f:/docs/images/retry-budget-states.png of 15//False/0, diff=Unified/False//-1/False//-1
          commit files, commit diff: yes cfile=2 of 5, cat=f:/src/Export/Options/ExportRetryOptions.cs of 8//False/0, cdiff=Unified/False/14/0/False//-1
        open-file:99
          all: no
        open-file:
          all: no
        open-file:src/Export/RetryBudget.cs
          files, diff, full page: yes file=6 of 9, at=f:/src/Export/RetryBudget.cs of 15//False/0, diff=Unified/False/74/1/False//-1
          commit files, commit diff: yes cfile=3 of 5, cat=f:/src/Export/RetryBudget.cs of 8//False/0, cdiff=Unified/False/74/1/False//-1
        open-file:/none.cs
          all: no
        line:5
          files, commit files: no
          diff, full page: yes diff=Unified/False/19/4/False//-1
          commit diff: yes cdiff=Unified/False/43/4/False//-1
        line:left:5
          files, commit files, commit diff: no
          diff, full page: yes diff=Unified/False/19/5/False//-1
        line:x
          all: no
        diff-mode:unified
          all: yes
        diff-mode:side-by-side
          files: yes diff=SideBySide/False//-1/False//-1, saved=SideBySide/False/Shown
          diff, full page: yes diff=SideBySide/False/16/Right1/False//-1, saved=SideBySide/False/Shown
          commit files: yes cdiff=SideBySide/False//-1/False//-1, saved=SideBySide/False/Shown
          commit diff: yes cdiff=SideBySide/False/43/Right0/False//-1, saved=SideBySide/False/Shown
        diff-mode:x
          all: no
        files-filter:retry
          files: yes at= of 11/retry/False/0
          diff, full page: yes at=f:/web/src/export/retryBudget.ts of 11/retry/False/0
          commit files: yes cat=f:/docs/images/retry-budget-states.png of 7/retry/False/0
          commit diff: yes cat= of 7/retry/False/0
        files-filter:
          all: yes
        hide-viewed:on
          files: yes at= of 15//True/0
          diff, full page: yes at=f:/web/src/export/retryBudget.ts of 15//True/0
          commit files, commit diff: no
        hide-viewed:x
          all: no
        find:retry
          files, commit files: no
          diff, full page: yes diff=Unified/False/19/6/True/retry/1
          commit diff: yes cdiff=Unified/False/43/0/True/retry/-1
        word:budget
          files, commit files: no
          diff, full page, commit diff: yes
        open-commit:2
          files: yes tab=Commits, commit=e9d71f5e, cat=f:/deploy/export-worker.yaml of 4//False/0
          diff: yes tab=Commits, file=-, commit=e9d71f5e, cat=f:/deploy/export-worker.yaml of 4//False/0
          full page: yes tab=Commits, file=-, full=False, commit=e9d71f5e, cat=f:/deploy/export-worker.yaml of 4//False/0
          commit files: yes commit=e9d71f5e, cat=f:/deploy/export-worker.yaml of 4//False/0
          commit diff: yes commit=e9d71f5e, cfile=-, cat=f:/deploy/export-worker.yaml of 4//False/0, cdiff=Unified/False//0/False//-1
        open-commit:99
          files: yes tab=Commits
          diff: yes tab=Commits, file=-
          full page: yes tab=Commits, file=-, full=False
          commit files, commit diff: no
        tab:overview
          files: yes tab=Overview
          diff: yes tab=Overview, file=-
          full page: yes tab=Overview, file=-, full=False
          commit files: yes tab=Overview, commit=-
          commit diff: yes tab=Overview, commit=-, cfile=-
        """;
}
