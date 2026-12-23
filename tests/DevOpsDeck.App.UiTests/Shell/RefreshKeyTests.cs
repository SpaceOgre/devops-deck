using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.SidePane;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// F5, pressed as a real key on whatever has the keyboard focus (not the command), refreshes the page's lists and, when a
/// side pane tab is shown, reads that tab's item from Azure DevOps again: the tab shows what the second answer says (not
/// the row a list read before), each request the page's refresh makes is made once, and the tab's item is read once (by
/// id, or with the page's own list when that list holds it). In a text box being typed in it refreshes as well and the
/// text stays. The pane (the page's selection and the tab beside, <see cref="DevOpsDeck.App.Shared.Panes.IPaneRefresh"/>)
/// reads again what it read on demand, each request once however many of the page, the tab and the pane want it, and
/// shows the second answer. Behind a confirm dialog or the open palette F5 does nothing; the palette's own Refresh still
/// refreshes.
/// Here are the places where the focus is the point; what F5 reads for a work item, a story, a version, a queued pull
/// request and a pull request beside is checked the same way on the shell alone (<c>RefreshReadsTests</c>).
/// Every wait is on the sync sources and the shell settling (no clock, no sleeps) and fails with what it waited for.
/// An order between an answer and a key or a close is set by holding the answer, never left to how fast it comes.
/// </summary>
public class RefreshKeyTests
{
    public enum Place
    {
        SideJobLogBesideSprints,
        DetailPane,
        SidePaneTab,
        OpenDiff,
        JobLogOnPipelines,
        JobOpenWithTheListFocused,
        FileTree,
        CommentsWithBoxClosed,
        HelpBesideSettings,
        FilterBoxBeingTyped,
        OpenCommit,
    }

    public enum Blocker
    {
        CommentDialog,
        Palette,
    }

    private const string Draft = "Half a sentence";
    private const string Edited = " (edited since)";

    [Test]
    [Arguments(Place.SideJobLogBesideSprints)]
    [Arguments(Place.DetailPane)]
    [Arguments(Place.SidePaneTab)]
    [Arguments(Place.OpenDiff)]
    [Arguments(Place.JobLogOnPipelines)]
    [Arguments(Place.JobOpenWithTheListFocused)]
    [Arguments(Place.FileTree)]
    [Arguments(Place.CommentsWithBoxClosed)]
    [Arguments(Place.HelpBesideSettings)]
    [Arguments(Place.FilterBoxBeingTyped)]
    [Arguments(Place.OpenCommit)]
    public async Task F5_refreshes_the_page_and_reads_the_tab_beside_once(Place place)
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var quiet = Quiet(fixtures!, test, window, shell);
                var (page, actions, side) = Setup(place);
                if (shell.CurrentPageKey != page)
                {
                    shell.NavigateTo(page);
                }

                foreach (var action in actions)
                {
                    shell.StartAction(action);
                    await quiet.WaitAsync($"after {action}");
                }

                if (side is not null && shell.SidePane.ActiveTab?.StartAction(side) != true)
                {
                    found.Add($"the side tab did not start {side}");
                    return;
                }

                var (focusTarget, draft) = await FocusAsync(window, shell, place, quiet);
                if (focusTarget is null)
                {
                    found.Add($"found nothing to focus: {window.GetVisualDescendants().OfType<LogView>().Count(l => l.IsEffectivelyVisible)} job logs shown, subject {(shell.CurrentPage as DevOpsDeck.App.Shared.Panes.IPanePage)?.SubjectName}, page {shell.CurrentPageKey}");
                    return;
                }

                if (!HasFocusIn(window, focusTarget))
                {
                    found.Add($"the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}, not on {Keys.Describe(focusTarget)}");
                    return;
                }

                await quiet.CheckRefreshAsync(
                    () => PressF5(window),
                    paneReads: place is Place.DetailPane or Place.OpenCommit,
                    showsText: place is Place.DetailPane,
                    job: place is Place.SideJobLogBesideSprints or Place.JobLogOnPipelines or Place.JobOpenWithTheListFocused,
                    found);

                if (draft is not null && draft.Text != Draft)
                {
                    found.Add($"F5 changed the text being typed to '{draft.Text}'");
                }

                if (draft is not null && !ReferenceEquals(window.FocusManager?.GetFocusedElement(), draft))
                {
                    found.Add($"F5 took the focus from the text box to {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                }
            },
            before: f => fixtures = f);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(Blocker.CommentDialog)]
    [Arguments(Blocker.Palette)]
    public async Task F5_does_nothing_behind_a_dialog_or_the_palette(Blocker blocker)
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var quiet = Quiet(fixtures!, test, window, shell);
                shell.NavigateTo(PullRequestsFeature.PageKey);
                shell.StartAction("select-pull-request:4821");
                shell.StartAction("open-beside:workitem:4150");
                await quiet.WaitAsync("the page and the tab beside");

                TextBox? draft = null;
                if (blocker == Blocker.CommentDialog)
                {
                    shell.StartAction("new-comment");
                    await quiet.WaitAsync("the comment dialog");
                    draft = window.GetVisualDescendants().OfType<TextBox>()
                        .FirstOrDefault(t => t.IsEffectivelyVisible && t.IsEnabled && t.FindAncestorOfType<ActionOverlay>() is not null);
                    if (draft is null || !draft.Focus(NavigationMethod.Pointer))
                    {
                        found.Add("no comment box to type in");
                        return;
                    }

                    draft.Text = Draft;
                    draft.CaretIndex = Draft.Length;
                }
                else
                {
                    shell.OpenPalette();
                }

                await quiet.WaitAsync("the dialog or palette open");
                var tabLoadedAt = shell.SidePane.ActiveTab?.LoadedAt;
                test.Time.Advance(TimeSpan.FromSeconds(1));
                var reads = await quiet.ReadsOf("F5", () =>
                {
                    window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
                    window.KeyRelease(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
                });

                if (reads.Count > 0)
                {
                    found.Add($"F5 behind the {blocker} read [{string.Join(", ", reads)}]");
                }

                if (shell.SidePane.ActiveTab?.LoadedAt != tabLoadedAt)
                {
                    found.Add($"F5 behind the {blocker} read the tab beside again");
                }

                if (blocker == Blocker.CommentDialog)
                {
                    if (!test.Services.Actions.IsConfirming)
                    {
                        found.Add("F5 closed the comment dialog");
                    }

                    if (draft!.Text != Draft || !ReferenceEquals(window.FocusManager?.GetFocusedElement(), draft))
                    {
                        found.Add($"F5 changed the draft to '{draft.Text}' or took its focus to {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                    }

                    return;
                }

                if (!shell.Palette.IsOpen)
                {
                    found.Add("F5 closed the palette");
                    return;
                }

                // The palette's own Refresh still refreshes.
                shell.Palette.OpenLevel("all");
                if (shell.Palette.Items.FirstOrDefault(c => c.Title == "Refresh") is not { } refresh)
                {
                    found.Add("the palette lists no Refresh");
                    return;
                }

                var byPalette = await quiet.ReadsOf("the palette's Refresh", () => shell.Palette.Run(refresh));
                if (byPalette.Count == 0)
                {
                    found.Add("the palette's Refresh read nothing");
                }
            },
            before: f => fixtures = f);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_held_F5_refreshes_once()
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var quiet = Quiet(fixtures!, test, window, shell);
                shell.NavigateTo(PullRequestsFeature.PageKey);
                shell.StartAction("select-pull-request:4821");
                shell.StartAction("focus:detail");
                await quiet.WaitAsync("the page");

                // The system repeats a held key's key-down without its key-up.
                test.Time.Advance(TimeSpan.FromSeconds(1));
                var once = await quiet.ReadsOf("one F5", () =>
                {
                    window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
                    window.KeyRelease(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
                });
                test.Time.Advance(TimeSpan.FromSeconds(1));
                var held = await quiet.ReadsOf("a held F5", () =>
                {
                    for (var i = 0; i < 5; i++)
                    {
                        window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
                    }

                    window.KeyRelease(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
                });

                if (once.Count == 0 || held.Count != once.Count)
                {
                    found.Add($"one F5 read {once.Count} times, a held one {held.Count}");
                }
            },
            before: f => fixtures = f);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Two_quick_F5_presses_read_a_pull_request_beside_for_the_second_only()
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var quiet = Quiet(fixtures!, test, window, shell);
                shell.NavigateTo("sprints");
                shell.StartAction("open-beside:pullrequest:4760");
                await quiet.WaitAsync("the tab beside");

                // The first press's read of the tab is still on its way when the second comes, which stops it: the pane
                // reads once, after the second read, and the first press's continuation does nothing.
                test.Time.Advance(TimeSpan.FromSeconds(1));
                var slow = new TaskCompletionSource();
                var tabReads = 0;
                fixtures!.Capture.Hold = uri => uri.Contains("_apis/git/pullrequests/4760?", StringComparison.Ordinal) && Interlocked.Increment(ref tabReads) == 1
                    ? slow.Task
                    : Task.CompletedTask;
                var reads = await quiet.ReadsOf("two F5", () =>
                {
                    PressF5(window);
                    PressF5(window);
                    slow.SetResult();
                });
                var links = reads.Count(r => r.Contains("/pullRequests/4760/workitems", StringComparison.Ordinal));
                if (Volatile.Read(ref tabReads) != 2)
                {
                    found.Add($"the tab was read {tabReads} times, not twice (the first held while the second press came)");
                }

                if (links != 1)
                {
                    found.Add($"two quick F5 presses read the pane's work item links {links} times: [{string.Join(", ", reads)}]");
                }
            },
            before: f => fixtures = f);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_tab_closed_right_after_F5_reads_nothing_for_its_pane()
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var quiet = Quiet(fixtures!, test, window, shell);
                shell.NavigateTo("sprints");
                shell.StartAction("open-beside:pullrequest:4760");
                await quiet.WaitAsync("the tab beside");

                test.Time.Advance(TimeSpan.FromSeconds(1));

                // The tab's read is held until the tab is closed: a key press runs the dispatcher's jobs, so an answer
                // already in would be shown, and the links read, while the tab was still open.
                var answer = new TaskCompletionSource();
                var tabReads = 0;
                fixtures!.Capture.Hold = uri =>
                {
                    if (!uri.Contains("_apis/git/pullrequests/4760?", StringComparison.Ordinal))
                    {
                        return Task.CompletedTask;
                    }

                    Interlocked.Increment(ref tabReads);
                    return answer.Task;
                };
                var reads = await quiet.ReadsOf("F5 and closing the tab", () =>
                {
                    PressF5(window);
                    shell.SidePane.CloseActive();
                    answer.SetResult();
                });
                if (Volatile.Read(ref tabReads) != 1)
                {
                    found.Add($"F5 read the tab {tabReads} times before it closed, not once");
                }

                if (reads.Any(r => r.Contains("/pullRequests/4760/workitems", StringComparison.Ordinal)))
                {
                    found.Add($"the closed tab's pane read its links: [{string.Join(", ", reads)}]");
                }
            },
            before: f => fixtures = f);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task F5_after_a_key_up_the_window_never_saw_refreshes_again()
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var quiet = Quiet(fixtures!, test, window, shell);
                shell.NavigateTo(PullRequestsFeature.PageKey);
                shell.StartAction("select-pull-request:4821");
                shell.StartAction("focus:detail");
                await quiet.WaitAsync("the page");

                // F5's key-up lands elsewhere (a drop-down is its own top level): the window sees only key-downs.
                test.Time.Advance(TimeSpan.FromSeconds(1));
                var first = await quiet.ReadsOf("F5 without its key-up", () => window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null));
                test.Time.Advance(TimeSpan.FromSeconds(2));
                var second = await quiet.ReadsOf("F5 a while later", () => window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null));
                if (first.Count == 0 || second.Count != first.Count)
                {
                    found.Add($"the first F5 read {first.Count} times, the next one {second.Count}");
                }
            },
            before: f => fixtures = f);

        await Assert.That(problems).IsEmpty();
    }

    private static RefreshCheck Quiet(DefaultFixtures fixtures, TestServices test, Window window, MainWindowViewModel shell) =>
        new(fixtures, test, shell, () => Layouts.SettleAsync(window));

    private static void PressF5(Window window)
    {
        window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
        window.KeyRelease(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
    }

    private static (string Page, string[] Actions, string? Side) Setup(Place place) => place switch
    {
        Place.SideJobLogBesideSprints => ("sprints", ["open-beside:pipelinerun:9120"], "open-job"),
        Place.DetailPane => (PullRequestsFeature.PageKey, ["select-pull-request:4821", "focus:detail"], null),
        Place.SidePaneTab => (PullRequestsFeature.PageKey, ["select-pull-request:4821", "open-beside:workitem:4150"], null),
        Place.OpenDiff => (PullRequestsFeature.PageKey, ["select-pull-request:4821", "open-file:/src/Export/RetryBudget.cs"], null),
        Place.JobLogOnPipelines or Place.JobOpenWithTheListFocused => ("pipelines", ["select-run:9120", "open-job"], null),
        Place.FileTree => (PullRequestsFeature.PageKey, ["select-pull-request:4821", "open-file:/src/Export/RetryBudget.cs"], null),
        Place.CommentsWithBoxClosed => (PullRequestsFeature.PageKey, ["select-pull-request:4833", "tab:comments", "focus:detail"], null),
        Place.HelpBesideSettings => (MainWindowViewModel.SettingsPage, ["tab:profile", "open-beside:help:deploy-targets"], null),
        Place.FilterBoxBeingTyped => (PullRequestsFeature.PageKey, [], null),
        Place.OpenCommit => (PullRequestsFeature.PageKey, ["select-pull-request:4821", "tab:commits", "open-commit:86f7e437", "open-file:/src/Export/RetryBudget.cs"], null),
        _ => throw new ArgumentOutOfRangeException(nameof(place)),
    };

    // Puts the focus in the case's control once what the case opened is drawn; on the Pipelines page the run is selected and
    // its job opened once the runs and the timeline are in, so those are asked again until the log is there (a few rounds).
    private static async Task<(Control? Target, TextBox? Draft)> FocusAsync(Window window, MainWindowViewModel shell, Place place, RefreshCheck quiet)
    {
        for (var round = 0; round < 4; round++)
        {
            await quiet.WaitAsync("the case set up");
            if (Focus(window, place) is ({ } target, var draft))
            {
                await quiet.WaitAsync("the focus given");
                return (target, draft);
            }

            if (place is Place.JobLogOnPipelines or Place.JobOpenWithTheListFocused)
            {
                shell.StartAction("select-run:9120");
                shell.StartAction("open-job");
            }
        }

        return (null, null);
    }

    // The control the case puts the keyboard focus in, and the text box being typed in (with the draft typed), if any.
    private static (Control? Target, TextBox? Draft) Focus(Window window, Place place)
    {
        var shown = window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
        Control? target = place switch
        {
            Place.SideJobLogBesideSprints => shown.OfType<LogView>().FirstOrDefault(l => l.FindAncestorOfType<SidePaneView>() is not null),
            Place.SidePaneTab or Place.HelpBesideSettings
                => shown.OfType<SidePaneView>().FirstOrDefault(),
            Place.OpenDiff => shown.OfType<FileDiffView>().FirstOrDefault(),
            Place.JobLogOnPipelines => shown.OfType<LogView>().FirstOrDefault(),
            Place.JobOpenWithTheListFocused => shown.OfType<LogView>().Any() ? shown.OfType<PaneFrame>().FirstOrDefault(f => f.Name == "ListFrame") : null,
            Place.FileTree => shown.OfType<FileTreeView>().FirstOrDefault(),
            Place.DetailPane or Place.CommentsWithBoxClosed
                => shown.OfType<PaneFrame>().FirstOrDefault(f => f.Name == "DetailFrame"),
            Place.OpenCommit => shown.OfType<FileDiffView>().FirstOrDefault(),
            Place.FilterBoxBeingTyped => shown.OfType<TextBox>().FirstOrDefault(t => t.Name == "SearchBox"),
            _ => null,
        };

        if (target is null)
        {
            return (null, null);
        }

        // Put the keyboard focus inside the target, as a click there would: its first focusable part.
        var into = target.Focusable && target.IsEffectivelyEnabled
            ? target
            : target.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(e => e.Focusable && e.IsEffectivelyVisible && e.IsEffectivelyEnabled);
        if (!(into?.Focus(NavigationMethod.Pointer) ?? false) && !HasFocusIn(window, target))
        {
            return (null, null);
        }

        if (target is TextBox box)
        {
            box.Text = Draft;
            box.CaretIndex = Draft.Length;
            return (target, box);
        }

        return (target, null);
    }

    private static bool HasFocusIn(Window window, Control target) =>
        window.FocusManager?.GetFocusedElement() is Control focused
        && (ReferenceEquals(focused, target) || focused.GetVisualAncestors().Contains(target));
}
