using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>Full-page diff and the other panes: what ends it, what survives, where the keyboard goes.</summary>
public class FullPageDiffPanesTests
{
    private const string File = "open-file:/src/Export/RetryBudget.cs";

    [Test]
    [Arguments(1440)]
    [Arguments(1000)]
    [Arguments(900)]
    public async Task The_files_tab_without_a_diff_gives_the_tree_the_whole_width(int width)
    {
        var (tree, grid) = await RunAsync(width, async run =>
        {
            var detail = await run.SelectAsync(4821);
            detail.StartAction("tab:files");
            await detail.AllLoaded;
            run.Settle();
            var view = run.View(detail);
            return (Named<Border>(view, "TreeColumnHost").Bounds.Width, Named<Grid>(view, "DiffGrid").Bounds.Width);
        });

        await Assert.That(grid).IsGreaterThan(0);
        await Assert.That(Math.Abs(tree - grid)).IsLessThan(1);
    }

    [Test]
    [Arguments(1440)]
    [Arguments(1000)]
    public async Task The_files_summary_beside_a_diff_is_not_clipped(int width)
    {
        var (needed, given, right, column) = await RunAsync(width, async run =>
        {
            var detail = await run.OpenDiffAsync(4821);
            var view = run.View(detail);
            var summary = Named<TextBlock>(view, "FilesSummary");
            var host = Named<Border>(view, "TreeColumnHost");
            if (!host.IsEffectivelyVisible)
            {
                return (0d, 0d, 0d, 0d);
            }

            var x = summary.TranslatePoint(new Point(summary.Bounds.Width, 0), host)!.Value.X;
            return (summary.TextLayout.Width, summary.Bounds.Width, x, host.Bounds.Width);
        });

        await Assert.That(needed).IsLessThanOrEqualTo(given + 0.5);
        await Assert.That(right).IsLessThanOrEqualTo(column + 0.5);
    }

    [Test]
    public async Task A_poll_that_moves_the_pull_request_to_another_group_keeps_the_full_page()
    {
        var result = await RunAsync(1600, async run =>
        {
            var page = (PullRequestsViewModel)run.Shell.CurrentPage!;
            page.Panel.IsOtherExpanded = true;
            var detail = await run.OpenDiffAsync(4830, "open-file:1");
            detail.EnterFullPageDiffCommand.Execute(null);
            run.Settle();
            var changes = 0;
            detail.PropertyChanged += (_, e) => changes += e.PropertyName is "IsFullPageDiff" or "IsDiffOpen" ? 1 : 0;
            var file = detail.FileDiff.Loaded;
            var row = detail.Selected;

            run.ChangeReviewing(items => items.Single(p => (int)p!["pullRequestId"]! == 4830)!["reviewers"]!.AsArray()
                .Single(r => (string)r!["id"]! == DefaultFixtures.Me.ToString())!["vote"] = 10);
            await RefreshAsync(page.Panel.Lists.ReviewingSource);
            await detail.AllLoaded;
            run.Settle();

            return (moved: page.Panel.Other.Any(r => r.Id == 4830) && !ReferenceEquals(row, detail.Selected), changes,
                full: detail.IsFullPageDiff, sameDiff: ReferenceEquals(file, detail.FileDiff.Loaded),
                expanded: run.Shell.Panes.IsExpanded);
        });

        await Assert.That(result.moved).IsTrue();
        await Assert.That(result.changes).IsEqualTo(0);
        await Assert.That(result.full).IsTrue();
        await Assert.That(result.sameDiff).IsTrue();
        await Assert.That(result.expanded).IsTrue();
    }

    [Test]
    public async Task A_selection_that_passes_through_none_keeps_the_full_page_and_one_that_stays_empty_ends_it()
    {
        var result = await RunAsync(1600, async run =>
        {
            var detail = await run.OpenDiffAsync(4821);
            detail.EnterFullPageDiffCommand.Execute(null);
            run.Settle();
            var row = detail.Selected;

            detail.Selected = null;
            detail.Selected = row;
            run.Settle();
            var survived = detail.IsFullPageDiff && detail.IsDiffOpen;

            detail.Selected = null;
            run.Settle();
            return (survived, ended: !detail.IsFullPageDiff && !run.Shell.Panes.IsExpanded);
        });

        await Assert.That(result.survived).IsTrue();
        await Assert.That(result.ended).IsTrue();
    }

    [Test]
    public async Task A_refresh_that_removes_every_pull_request_keeps_the_full_page_of_the_one_being_read()
    {
        var result = await RunAsync(1600, async run =>
        {
            var page = (PullRequestsViewModel)run.Shell.CurrentPage!;
            var detail = await run.OpenDiffAsync(4821);
            detail.EnterFullPageDiffCommand.Execute(null);
            run.Settle();

            run.Fixtures.Capture.MapBody = (uri, body) =>
                uri.Contains("creatorId", StringComparison.Ordinal) || uri.Contains("reviewerId", StringComparison.Ordinal)
                    ? """{"count":0,"value":[]}"""
                    : body;
            await RefreshAsync(page.Panel.Lists.CreatedSource);
            await RefreshAsync(page.Panel.Lists.ReviewingSource);
            run.Settle();

            return (kept: page.Panel.Detail.Selection.Kept?.Id, full: detail.IsFullPageDiff && detail.IsDiffOpen && run.Shell.Panes.IsExpanded);
        });

        await Assert.That(result.kept).IsEqualTo(4821);
        await Assert.That(result.full).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task The_palette_lists_no_pane_commands_and_only_what_is_on_screen(bool fromSide)
    {
        var titles = await RunAsync(1600, async run =>
        {
            await run.SelectAsync(4821);
            run.Shell.OpenBeside(new ItemRef(PullRequestsFeature.ItemKind, "4783"));
            await run.Shell.WhenIdleAsync();
            var detail = fromSide ? (PullRequestDetailViewModel)run.Shell.SidePane.Content! : run.PageDetail;
            detail.StartAction("open-file:1");
            await detail.AllLoaded;
            run.Settle();
            run.Shell.Panes.Focus(fromSide ? Pane.Side : Pane.Detail);
            detail.EnterFullPageDiffCommand.Execute(null);
            run.Settle();
            return run.Shell.BuildCommands().Select(c => c.Title).ToList();
        });

        await Assert.That(titles.Where(t => t.StartsWith("View: ", StringComparison.Ordinal) || t.StartsWith("Side pane: ", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(titles).Contains(PullRequestActions.LeaveFullPageTitle);

        // One subject, so its commands are not named by it.
        await Assert.That(titles.Where(t => t.StartsWith('!'))).IsEmpty();
    }

    [Test]
    [Arguments("focus:list")]
    [Arguments("hide-list")]
    [Arguments("toggle-side")]
    [Arguments("open-beside:pullrequest:4783")]
    [Arguments("page-command")]
    public async Task What_needs_another_pane_ends_the_full_page_first(string what)
    {
        var result = await RunAsync(1600, async run =>
        {
            await run.SelectAsync(4821);
            run.Shell.OpenBeside(new ItemRef("workitem", "4150"));
            await run.Shell.WhenIdleAsync();
            run.Shell.Panes.Focus(Pane.Detail);
            var detail = await run.OpenDiffAsync(4821);
            detail.EnterFullPageDiffCommand.Execute(null);
            run.Settle();

            var done = what == "page-command"
                ? Run(run.Shell.BuildCommands().Single(c => c.Title == "Pull requests: filter by title or id"))
                : run.Shell.StartAction(what);
            await run.Shell.WhenIdleAsync();
            run.Settle();
            return (done, ended: !detail.IsFullPageDiff && !run.Shell.Panes.IsExpanded);
        });

        await Assert.That(result.done).IsTrue();
        await Assert.That(result.ended).IsTrue();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task Leaving_through_another_tab_gives_the_keyboard_to_the_pane(bool fromSide, bool byPalette)
    {
        var result = await RunAsync(1600, async run =>
        {
            var detail = fromSide ? await run.OpenBesideDiffAsync(4821) : await run.OpenDiffAsync(4821);
            detail.EnterFullPageDiffCommand.Execute(null);
            run.Settle();

            if (byPalette)
            {
                run.Shell.Palette.Open([run.Shell.BuildCommands().Single(c => c.Title == "Pull request: show comments")]);
                run.Settle();
                _ = run.Shell.Palette.OpenLevel("all");
                run.Shell.Palette.RunSelected(inBrowser: false);
            }
            else
            {
                run.Press(Key.D2, PhysicalKey.Digit2);
            }

            await detail.AllLoaded;
            run.Settle();
            var focused = run.Window.FocusManager?.GetFocusedElement() as Control;
            var thread = detail.Comments.SelectedThread;
            run.Press(Key.J, PhysicalKey.J);
            return (ended: !detail.IsFullPageDiff && detail.IsCommentsTab, visible: focused is { IsEffectivelyVisible: true },
                moved: !ReferenceEquals(thread, detail.Comments.SelectedThread));
        });

        await Assert.That(result.ended).IsTrue();
        await Assert.That(result.visible).IsTrue();
        await Assert.That(result.moved).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Z_enters_and_leaves_and_3_leaves_the_open_diff_alone(bool fromSide)
    {
        var result = await RunAsync(1600, async run =>
        {
            var detail = fromSide ? await run.OpenBesideDiffAsync(4821) : await run.OpenDiffAsync(4821);
            run.Press(Key.D3, PhysicalKey.Digit3);
            var keptEmbedded = detail.IsDiffOpen;
            run.Press(Key.Z, PhysicalKey.Z);
            var entered = detail.IsFullPageDiff;
            run.Press(Key.D3, PhysicalKey.Digit3);
            var keptFull = detail.IsFullPageDiff && detail.IsDiffOpen;
            detail.SelectTab("files");
            run.Settle();
            var keptClick = detail.IsFullPageDiff && detail.IsDiffOpen;
            run.Press(Key.Z, PhysicalKey.Z);
            var left = !detail.IsFullPageDiff && detail.IsDiffOpen;
            return (keptEmbedded, entered, keptFull, keptClick, left);
        });

        await Assert.That(result.keptEmbedded).IsTrue();
        await Assert.That(result.entered).IsTrue();
        await Assert.That(result.keptFull).IsTrue();
        await Assert.That(result.keptClick).IsTrue();
        await Assert.That(result.left).IsTrue();
    }

    [Test]
    [Arguments("All commands…", "Go to Pull requests")]
    [Arguments("All pages…", "Go to Pull requests")]
    [Arguments("All commands…", "Go to Sprints")]
    [Arguments("All commands…", "recent")]
    public async Task A_page_or_item_opened_from_the_palette_s_levels_ends_the_full_page_first(string level, string what)
    {
        var result = await RunAsync(1600, async run =>
        {
            await run.SelectAsync(4821);
            run.Shell.OpenBeside(new ItemRef("workitem", "4150"));
            run.Shell.OpenBeside(new ItemRef("pipelinerun", "9132"));
            await run.Shell.WhenIdleAsync();
            run.Shell.Panes.Focus(Pane.Detail);
            var detail = await run.OpenDiffAsync(4821);
            detail.EnterFullPageDiffCommand.Execute(null);
            run.Settle();

            run.Shell.OpenPalette();
            var palette = run.Shell.Palette;
            palette.Run(palette.Rows.OfType<PaletteEntry>().Single(e => e.Label == level).Command);
            var rows = palette.Rows.OfType<PaletteEntry>().Select(e => e.Command).ToList();
            var panes = rows.Count(c => c.Group?.Kind == PaletteGroupKind.Panes);
            var row = what == "recent"
                ? rows.First(c => c.Group?.Kind == PaletteGroupKind.Recent)
                : rows.Single(c => c.Title == what);
            palette.Run(row);
            await run.Shell.WhenIdleAsync();
            run.Settle();
            return (panes, ended: !run.Shell.Panes.IsExpanded);
        });

        await Assert.That(result.panes).IsEqualTo(0);
        await Assert.That(result.ended).IsTrue();
    }

    [Test]
    public async Task The_full_page_row_has_its_icon_both_ways()
    {
        var icons = await RunAsync(1600, async run =>
        {
            var detail = await run.OpenDiffAsync(4821);
            string? Icon(string title) => run.Shell.BuildCommands().Single(c => c.Title == title).IconKey;
            var enter = Icon(PullRequestActions.FullPageDiff.Title);
            detail.EnterFullPageDiffCommand.Execute(null);
            run.Settle();
            return (enter, leave: Icon(PullRequestActions.LeaveFullPageTitle));
        });

        await Assert.That(icons).IsEqualTo(("Icon.FullPage", "Icon.FullPage"));
    }

    [Test]
    public async Task The_full_page_action_needs_an_open_diff()
    {
        var result = await RunAsync(1600, async run =>
        {
            var detail = await run.SelectAsync(4821);
            var without = run.Shell.StartAction(PullRequestActions.FullPageDiff.Name);
            await run.OpenDiffAsync(4821);
            var with = run.Shell.StartAction(PullRequestActions.FullPageDiff.Name);
            run.Settle();
            return (without, with, full: detail.IsFullPageDiff);
        });

        await Assert.That(result.without).IsFalse();
        await Assert.That(result.with).IsTrue();
        await Assert.That(result.full).IsTrue();
    }

    private static bool Run(PaletteCommand command)
    {
        command.Run();
        return true;
    }

    private static T Named<T>(Visual view, string name)
        where T : Control =>
        view.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static async Task RefreshAsync<T>(SyncSource<T> source)
        where T : class
    {
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed;
    }

    private static Task<T> RunAsync<T>(int width, Func<Harness, Task<T>> test) =>
        HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var services = fixtures.Services();
            var (shell, window) = ShellWindow.Create(services, width);
            window.Show();
            try
            {
                shell.Start(PullRequestsFeature.PageKey);
                await shell.WhenIdleAsync();
                return await test(new Harness(fixtures, shell, window));
            }
            finally
            {
                window.Close();
            }
        });

    private sealed record Harness(DefaultFixtures Fixtures, MainWindowViewModel Shell, MainWindow Window)
    {
        public PullRequestDetailViewModel PageDetail => ((PullRequestsViewModel)Shell.CurrentPage!).Panel.Detail;

        public void Settle()
        {
            for (var i = 0; i < 4; i++)
            {
                Dispatcher.UIThread.RunJobs();
                Window.UpdateLayout();
            }
        }

        public void Press(Key key, PhysicalKey physical)
        {
            Window.KeyPress(key, RawInputModifiers.None, physical, null);
            Window.KeyRelease(key, RawInputModifiers.None, physical, null);
            Settle();
        }

        public PullRequestDetailView View(PullRequestDetailViewModel detail) =>
            Window.GetVisualDescendants().OfType<PullRequestDetailView>().Single(v => ReferenceEquals(v.DataContext, detail));

        public async Task<PullRequestDetailViewModel> SelectAsync(int id)
        {
            Shell.StartAction($"select-pull-request:{id}");
            await Shell.WhenIdleAsync();
            Settle();
            return PageDetail;
        }

        public async Task<PullRequestDetailViewModel> OpenDiffAsync(int id, string action = File)
        {
            var detail = PageDetail.Selected?.Id == id ? PageDetail : await SelectAsync(id);
            detail.StartAction(action);
            await detail.AllLoaded;
            Settle();
            return detail;
        }

        public async Task<PullRequestDetailViewModel> OpenBesideDiffAsync(int id)
        {
            await SelectAsync(4783);
            Shell.OpenBeside(new ItemRef(PullRequestsFeature.ItemKind, id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            await Shell.WhenIdleAsync();
            var detail = (PullRequestDetailViewModel)Shell.SidePane.Content!;
            detail.StartAction(File);
            await detail.AllLoaded;
            Settle();
            return detail;
        }

        public void ChangeReviewing(Action<JsonArray> change)
        {
            var previous = Fixtures.Capture.MapBody;
            Fixtures.Capture.MapBody = (uri, body) =>
            {
                body = previous?.Invoke(uri, body) ?? body;
                if (!uri.Contains("reviewerId", StringComparison.Ordinal))
                {
                    return body;
                }

                var list = JsonNode.Parse(body)!.AsObject();
                change(list["value"]!.AsArray());
                return list.ToJsonString();
            };
        }
    }
}
