using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.SidePane;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// A side tab moved to the main area in the real window: where it, the page's selection and the footer are drawn at the
/// widths the layout rules name, that the same views move with what only they know, and where the keyboard goes.
/// </summary>
public class MainAreaWindowTests
{
    private static readonly string[] _items =
        ["pullrequest:4760", "workitem:4150", "pipelinerun:9132", "approval:5a3c1e00-0000-4000-8000-00000000a132", "help:" + HelpTopics.All[0].Id];

    private static readonly int[] _wideAndNarrow = [1440, 920];

    [Test]
    public async Task Every_kind_and_the_selection_beside_it_fit_at_every_named_width_and_the_focus_stays()
    {
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await OpenAsync(window, shell, _items);
                var limits = LayoutWidths.Limits();
                var wideFrom = (int)Math.Round(limits.DetailMin + limits.SideMin + limits.Splitter + LayoutWidths.Token("Size.Rail"));
                foreach (var tab in shell.SidePane.Tabs.ToList())
                {
                    shell.SidePane.Main.Move(tab);
                    await shell.WhenIdleAsync();
                    foreach (var focused in (Pane[])[Pane.Detail, Pane.Side])
                    {
                        shell.Panes.Focus(focused);
                        foreach (var width in LayoutWidths.NamedOnly(1600, 900).Union([wideFrom, wideFrom - 1]).OrderDescending())
                        {
                            window.Width = width;
                            await Layouts.SettleAsync(window);
                            Check(window, shell, focused, width >= wideFrom, $"{tab.Tab.Name}, {focused} at {width} px", found);
                            checks++;
                        }
                    }

                    window.Width = 1440;
                    shell.SidePane.Main.Back();
                    await Layouts.SettleAsync(window);
                    if (!Part(window, "PageHost").IsVisible || Part(window, "MainItem").IsVisible || Part(window, "MainFooter").IsVisible
                        || window.SideLayout.Mode != PaneMode.Wide || window.SideLayout.List <= 0)
                    {
                        found.Add($"{tab.Tab.Name}: not the normal layout after going back ({window.SideLayout})");
                    }
                }
            },
            startPage: SprintsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsGreaterThanOrEqualTo(_items.Length * 2 * 6);
    }

    // Wide: the item left of the side pane, the page's detail pane under its strip. Narrow: the focused one under the strip.
    private static void Check(MainWindow window, MainWindowViewModel shell, Pane focused, bool wide, string at, List<string> found)
    {
        if (shell.Panes.Focused != focused)
        {
            found.Add($"{at}: the focus moved to {shell.Panes.Focused}");
        }

        var (item, side, footer) = (Part(window, "MainItem"), Part(window, "Side"), Part(window, "MainFooter"));
        var detail = window.GetVisualDescendants().OfType<Control>().First(PaneStage.GetIsDetail);
        var strip = Boxes.Visible(side.GetVisualDescendants().OfType<ItemTabStrip>().Single(), window);
        var itemBox = Boxes.Visible(item, window);
        var detailBox = Boxes.Visible(detail, window);
        var footerBox = Boxes.Visible(footer, window);
        if (window.SideLayout.Mode != (wide ? PaneMode.Wide : PaneMode.Narrow))
        {
            found.Add($"{at}: {window.SideLayout.Mode}");
            return;
        }

        var showsItem = wide || focused == Pane.Detail;
        var showsPage = wide || focused == Pane.Side;
        if (itemBox.Width > 0 != showsItem || detailBox.Width > 0 != showsPage)
        {
            found.Add($"{at}: the item {itemBox}, the page's selection {detailBox}");
        }

        foreach (var (name, box) in new[] { ("the item", itemBox), ("the selection", detailBox) }.Where(b => b.Item2.Width > 0))
        {
            var under = !wide || name == "the selection";
            if (under && (box.Y < strip.Bottom - 1 || Math.Abs(box.X - strip.X) > 1))
            {
                found.Add($"{at}: {name} {box} is not under the strip {strip}");
            }

            if (box.Bottom > footerBox.Y + 1 || box.Right > window.Width + 1)
            {
                found.Add($"{at}: {name} {box} runs under the footer {footerBox} or out of the window");
            }
        }

        if (wide && itemBox.Right > detailBox.X + 1)
        {
            found.Add($"{at}: the item {itemBox} lies over the selection {detailBox}");
        }

        if (wide && itemBox.Width < LayoutWidths.Limits().DetailMin - 1)
        {
            found.Add($"{at}: the item has {itemBox.Width} px");
        }

        // One footer, and no button out of its pane.
        var footers = window.GetVisualDescendants().OfType<PaneFooter>().Where(f => f.IsEffectivelyVisible && f.Bounds.Height > 0).ToList();
        if (footers.Count != 1 || footers[0] != footer)
        {
            found.Add($"{at}: {footers.Count} footers");
        }

        foreach (var (pane, box) in new[] { (item, itemBox), (detail, detailBox) }.Where(p => p.Item2.Width > 0))
        {
            foreach (var button in pane.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0))
            {
                var bounds = Boxes.OrEmpty(button, window);
                if (bounds.X < box.X - 1 || (bounds.Right > box.Right + 1 && Boxes.Visible(button, window).Width > 0))
                {
                    found.Add($"{at}: {Keys.Describe(button)} {bounds} leaves its pane {box}");
                }
            }
        }
    }

    [Test]
    public async Task The_same_view_moves_with_its_scroll_place_its_tab_and_its_text_and_nothing_is_read()
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await OpenAsync(window, shell, "pullrequest:4821", "pipelinerun:9132");
                shell.SidePane.Activate(shell.SidePane.Tabs[0]);
                shell.Panes.Focus(Pane.Side);
                await Layouts.SettleAsync(window);
                var list = Scroller(Part(window, "PageHost"));
                list.Offset = new Vector(0, 60);
                var view = window.GetVisualDescendants().OfType<PullRequestDetailView>().Single(v => v.IsEffectivelyVisible && Part(window, "Side").IsVisualAncestorOf(v));
                var body = Scroller(view);
                body.Offset = new Vector(0, 120);

                // The story's pane with its long text open, so there is something to scroll.
                window.GetVisualDescendants().OfType<FoldedContent>().First(f => f.IsEffectivelyVisible && f.DataContext is WorkItemDetailViewModel).IsOpen = true;
                await Layouts.SettleAsync(window);
                var selection = Scroller(window.GetVisualDescendants().OfType<Control>().First(PaneStage.GetIsDetail));
                selection.Offset = new Vector(0, 140);
                await Layouts.SettleAsync(window);
                if (list.Offset.Y == 0 || body.Offset.Y == 0 || selection.Offset.Y == 0)
                {
                    found.Add("nothing to scroll: the test shows nothing");
                }

                var detail = (PullRequestDetailViewModel)shell.SidePane.Content!;
                var places = (list.Offset, body.Offset, selection.Offset);
                await shell.WhenIdleAsync();
                var sent = fixtures!.Capture.Sent.Count;
                foreach (var width in _wideAndNarrow)
                {
                    window.Width = width;
                    await Layouts.SettleAsync(window);
                    places = (list.Offset, body.Offset, selection.Offset);
                    Keys.Press(window, Key.Z, RawInputModifiers.Shift);
                    await Layouts.SettleAsync(window);
                    if (!Part(window, "MainItem").IsVisualAncestorOf(view) || !view.IsEffectivelyVisible)
                    {
                        found.Add($"{width} px: another view in the main area");
                    }

                    if (body.Offset.Y == 0)
                    {
                        found.Add($"{width} px: the item lost its scroll place in the main area");
                    }

                    Keys.Press(window, Key.Escape, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    if (!Part(window, "Side").IsVisualAncestorOf(view))
                    {
                        found.Add($"{width} px: another view beside after going back");
                    }

                    if ((list.Offset, body.Offset, selection.Offset) != places)
                    {
                        found.Add($"{width} px: scrolled from {places} to {(list.Offset, body.Offset, selection.Offset)}");
                    }
                }

                await shell.WhenIdleAsync();
                NothingSent("moving there and back at two widths");

                // The files' filter, typed and not finished.
                window.Width = 1440;
                shell.SidePane.StartAction("tab:files");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                detail.FileTree.FilterText = "retry";
                await Layouts.SettleAsync(window);
                await shell.WhenIdleAsync();
                sent = fixtures.Capture.Sent.Count;
                var tabs = shell.SidePane.Tabs.Count;
                Keys.Press(window, Key.Z, RawInputModifiers.Shift);
                await Layouts.SettleAsync(window);
                if (!ReferenceEquals(shell.SidePane.Main.Content, detail) || detail.FileTree.FilterText != "retry" || !detail.IsFilesTab)
                {
                    found.Add("the section tab or the filter's text was lost on the way");
                }

                if (shell.SidePane.Tabs.Count != tabs - 1)
                {
                    found.Add("the item is still a tab beside");
                }

                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                NothingSent("moving there and back with the files open");

                void NothingSent(string when)
                {
                    foreach (var (method, uri) in fixtures!.Capture.Sent.Skip(sent))
                    {
                        found.Add($"{when}: {method} {uri}");
                    }
                }
            },
            before: f => fixtures = f,
            startPage: SprintsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_keys_act_on_the_item_and_the_selection_beside_and_esc_goes_back_where_the_focus_was()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await OpenAsync(window, shell, "pullrequest:4821", "workitem:4150");
                var page = (IPanePage)shell.CurrentPage!;
                var row = page.Subject!.Ref;
                void Is(bool ok, string what)
                {
                    if (!ok)
                    {
                        found.Add($"{what}: focus {shell.Panes.Focused}, keyboard {Keys.Describe(window.FocusManager?.GetFocusedElement())}, notice {shell.Panes.Notice}");
                    }
                }

                async Task Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    Keys.Press(window, key, modifiers);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                bool KeyboardIn(string part) => window.FocusManager?.GetFocusedElement() is Visual v && Part(window, part).IsVisualAncestorOf(v);

                // From the list: Task 4150 to the main area, the keyboard with it.
                shell.Panes.FocusRows();
                await Layouts.SettleAsync(window);
                await Press(Key.Z, RawInputModifiers.Shift);
                Is(shell.Panes.IsMainFocused && KeyboardIn("MainItem"), "after Shift+Z in the list");

                await Press(Key.J);
                await Press(Key.K);
                await Press(Key.Down);
                Is(page.Subject!.Ref == row, "j, k and Down left the row alone");
                await Press(Key.B, RawInputModifiers.Control);
                Is(shell.Panes.Notice?.StartsWith("Ctrl+B does nothing here", StringComparison.Ordinal) == true, "Ctrl+B says why not");

                // Beside: the page's selection, with the page's own keys.
                await Press(Key.L);
                Is(shell.Panes.IsDetailFocused && KeyboardIn("PageHost"), "l goes to the selection beside");
                await Press(Key.J);
                Is(page.Subject!.Ref == row, "j beside moves links, not the row");
                await Press(Key.Tab, RawInputModifiers.Control);
                Is(shell.SidePane.ActiveTab?.Ref.Id == "4821" && KeyboardIn("Side"), "Ctrl+Tab goes to !4821 beside");

                // A second step, and back twice.
                await Press(Key.Z, RawInputModifiers.Shift);
                Is(shell.SidePane.Main.Tab?.Ref.Id == "4821" && KeyboardIn("MainItem"), "Shift+Z beside moves !4821 over");
                await Press(Key.Escape);
                Is(shell.SidePane.Main.Tab?.Ref.Id == "4150" && KeyboardIn("Side"), "Esc goes back one step");
                await Press(Key.H);
                Is(shell.Panes.IsMainFocused && KeyboardIn("MainItem"), "h goes to the item");
                await Press(Key.Escape);
                Is(!shell.SidePane.Main.IsShown && shell.Panes.Focused == Pane.List && KeyboardIn("PageHost") && page.Subject!.Ref == row, "Esc goes back to the list");
            },
            startPage: SprintsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Esc_closes_what_is_open_in_the_item_first_and_z_is_still_the_full_page_diff()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await OpenAsync(window, shell, "pullrequest:4821");
                shell.SidePane.StartAction("open-file:/src/Export/RetryBudget.cs");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var detail = (PullRequestDetailViewModel)shell.SidePane.Content!;

                async Task Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    Keys.Press(window, key, modifiers);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                shell.Panes.Focus(Pane.Side);
                await Layouts.SettleAsync(window);
                await Press(Key.Z, RawInputModifiers.Shift);
                var item = Part(window, "MainItem");
                if (!detail.IsDiffOpen || !shell.SidePane.Main.IsShown)
                {
                    found.Add("Shift+Z in a diff did not move it with the diff open");
                }

                await Press(Key.Z);
                var full = Boxes.Visible(item, window);
                if (!detail.IsFullPageDiff || !shell.Panes.IsExpanded || full.Right < window.Width - 1 || Part(window, "Side").IsEffectivelyVisible)
                {
                    found.Add($"Z in the main area did not give the diff the page ({full})");
                }

                await Press(Key.Escape);
                if (detail.IsFullPageDiff || !detail.IsDiffOpen || !shell.SidePane.Main.IsShown || !Part(window, "Side").IsEffectivelyVisible)
                {
                    found.Add("the first Esc did not end full page only");
                }

                await Press(Key.Escape);
                if (detail.IsDiffOpen || !shell.SidePane.Main.IsShown)
                {
                    found.Add("the second Esc did not close the diff only");
                }

                await Press(Key.Escape);
                if (shell.SidePane.Main.IsShown)
                {
                    found.Add("the third Esc did not go back");
                }
            },
            startPage: SprintsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_full_page_diff_of_the_selection_beside_takes_the_keys_and_not_the_item_behind_it()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                var page = (PullRequestsViewModel)shell.CurrentPage!;
                await OpenAsync(window, shell, "pullrequest:4760", "workitem:4150");
                var row = ((IPanePage)page).Subject!;
                var selection = (PullRequestDetailViewModel)((IPanePage)page).SubjectContent!;
                shell.SidePane.Main.Move(shell.SidePane.Tabs[0]);
                await shell.WhenIdleAsync();
                var item = shell.SidePane.Main.Tab!.Ref;

                async Task Press(Key key)
                {
                    Keys.Press(window, key, RawInputModifiers.None);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                void Is(bool ok, string what)
                {
                    if (!ok)
                    {
                        found.Add($"{what}: focus {shell.Panes.Focused}, footer {shell.Panes.SideSubject}, asked {shell.Services.Actions.PendingSubject ?? "nothing"}, main {shell.SidePane.Main.Tab?.Ref}, keyboard {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                    }
                }

                if (row.Ref.Kind != item.Kind || row.Ref == item)
                {
                    found.Add($"the test shows nothing: {row.Ref} beside {item}");
                }

                // By key, and by its button while the item in the main area has the focus.
                foreach (var width in _wideAndNarrow)
                {
                    foreach (var byKey in (bool[])[true, false])
                    {
                        window.Width = width;
                        selection.StartAction("open-file:1");
                        await shell.WhenIdleAsync();
                        await Layouts.SettleAsync(window);
                        shell.Panes.Focus(Pane.Side);
                        await Layouts.SettleAsync(window);
                        var at = $"{width} px, {(byKey ? "Z" : "the button")}";
                        if (byKey)
                        {
                            await Press(Key.Z);
                        }
                        else
                        {
                            shell.Panes.Focus(Pane.Detail);
                            selection.EnterFullPageDiffCommand.Execute(null);
                            await shell.WhenIdleAsync();
                            await Layouts.SettleAsync(window);
                        }

                        Is(selection.IsFullPageDiff && shell.Panes.IsExpanded && Part(window, "PageHost").IsEffectivelyVisible, $"{at}: no full page");
                        Is(shell.Panes.IsDetailFocused, $"{at}: the selection has not the focus");
                        Is(!shell.BuildCommands().Any(c => c.Title.Contains("4760", StringComparison.Ordinal)), $"{at}: the palette lists what is not on screen");

                        await Press(Key.A);

                        // The policies are read before an approval is asked about.
                        await Layouts.UntilAsync(window, () => shell.Services.Actions.IsConfirming, $"{at}: the approval is asked about");
                        Is(shell.Services.Actions.PendingSubject?.Contains(row.Title!, StringComparison.Ordinal) == true, $"{at}: A is for another item");
                        shell.Services.Actions.Cancel();
                        await Layouts.SettleAsync(window);

                        await Press(Key.Escape);
                        Is(!selection.IsFullPageDiff && selection.IsDiffOpen && shell.SidePane.Main.Tab?.Ref == item, $"{at}: Esc did not end the full page only");
                        if (selection.IsFileTreeFocused)
                        {
                            // The tree beside the diff had the keys: its Esc goes to the diff first.
                            await Press(Key.Escape);
                            Is(!selection.IsFileTreeFocused && selection.IsDiffOpen, $"{at}: Esc in the tree did not go to the diff");
                        }

                        await Press(Key.Escape);
                        Is(!selection.IsDiffOpen && shell.SidePane.Main.Tab?.Ref == item, $"{at}: Esc did not close the diff only");
                    }
                }
            },
            startPage: PullRequestsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task What_is_scrolled_or_opened_in_the_main_area_keeps_its_place_on_the_way_back()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await OpenAsync(window, shell, "pullrequest:4821");
                shell.Panes.Focus(Pane.Side);
                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<PullRequestDetailView>().Single(v => v.IsEffectivelyVisible && Part(window, "Side").IsVisualAncestorOf(v));
                var detail = (PullRequestDetailViewModel)shell.SidePane.Content!;
                var body = Scroller(view);
                body.Offset = new Vector(0, 120);
                await Layouts.SettleAsync(window);

                Keys.Press(window, Key.Z, RawInputModifiers.Shift);
                await Layouts.SettleAsync(window);
                body.Offset = new Vector(0, 7);
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (body.Offset.Y != 7 || shell.SidePane.Main.IsShown)
                {
                    found.Add($"scrolled to 7 in the main area, {body.Offset.Y} after going back");
                }

                // Two moves left in one go: the first item's place, which the second move did not touch, comes back.
                body.Offset = new Vector(0, 120);
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.Z, RawInputModifiers.Shift);
                await Layouts.SettleAsync(window);
                await OpenAsync(window, shell, "workitem:4150");
                shell.SidePane.ToggleMain();
                await Layouts.SettleAsync(window);
                shell.SidePane.Main.Leave();
                shell.SidePane.Activate(shell.SidePane.Tabs.Single(t => t.Tab.Ref.Id == "4821"));
                await Layouts.SettleAsync(window);
                if (body.Offset.Y != 120)
                {
                    found.Add($"scrolled to 120 before two moves, {body.Offset.Y} after leaving both");
                }

                // Another file opened there: it does not get the first one's place.
                detail.StartAction("open-file:/src/Export/RetryBudget.cs");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var diff = view.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "DiffScroll");
                diff.Offset = new Vector(0, 200);
                await Layouts.SettleAsync(window);
                var first = diff.Offset.Y;
                Keys.Press(window, Key.Z, RawInputModifiers.Shift);
                await Layouts.SettleAsync(window);
                detail.StartAction("open-file:1");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var opened = diff.Offset.Y;
                shell.SidePane.Main.Back();
                await Layouts.SettleAsync(window);
                if (first == 0 || first == opened || diff.Offset.Y != opened)
                {
                    found.Add($"{diff.Extent} in {diff.Viewport}: the first file at {first}, the second opened at {opened} and at {diff.Offset.Y} after going back");
                }
            },
            startPage: SprintsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_held_esc_goes_back_one_step_and_an_unfinished_comment_is_kept_on_the_way()
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await OpenAsync(window, shell, "workitem:4150", "pullrequest:4821");
                shell.Panes.Focus(Pane.Side);
                await Layouts.SettleAsync(window);
                var (side, actions) = (shell.SidePane, shell.Services.Actions);

                async Task HoldEsc()
                {
                    for (var i = 0; i < 5; i++)
                    {
                        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
                        await Layouts.SettleAsync(window);
                    }

                    window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
                }

                // !4821, then Task 4150 over it.
                side.ToggleMain();
                side.Activate(side.Tabs.Single(t => t.Tab.Ref.Id == "4150"));
                shell.Panes.Focus(Pane.Side);
                side.ToggleMain();
                await Layouts.SettleAsync(window);
                await HoldEsc();
                if (side.Main.Tab?.Ref.Id != "4821" || !shell.Panes.IsSideFocused)
                {
                    found.Add($"a held Esc: {side.Main.Tab?.Ref.ToString() ?? "no item"} in the main area, focus {shell.Panes.Focused}");
                }

                shell.Panes.Focus(Pane.Detail);
                side.Main.StartAction("open-file:1");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                await HoldEsc();
                if (side.Main.Tab?.Ref.Id != "4821" || ((PullRequestDetailViewModel)side.Main.Content!).IsDiffOpen)
                {
                    found.Add("a held Esc did not close the diff only");
                }

                await HoldEsc();
                if (side.Main.IsShown || side.ActiveTab?.Ref.Id != "4821" || !shell.Panes.IsSideFocused)
                {
                    found.Add($"the last held Esc: focus {shell.Panes.Focused}, {side.ActiveTab?.Ref} beside");
                }

                // A comment is typed in its dialog, over the panes: the keys stay there, and a move under it leaves it alone.
                side.StartAction("new-comment");
                await shell.WhenIdleAsync();
                shell.StartAction("comment:Half a thought");
                await Layouts.SettleAsync(window);
                var pending = actions.Pending;
                var sent = fixtures!.Capture.Sent.Count(r => r.Method != "GET");
                Keys.Press(window, Key.Z, RawInputModifiers.Shift);
                await Layouts.SettleAsync(window);
                if (side.Main.IsShown)
                {
                    found.Add("Shift+Z in the comment moved the item");
                }

                side.ToggleMain();
                await Layouts.SettleAsync(window);
                Kept("in the main area");
                side.Main.Back();
                await Layouts.SettleAsync(window);
                Kept("after going back");

                void Kept(string when)
                {
                    var box = window.GetVisualDescendants().OfType<ConfirmDialog>().SelectMany(d => d.GetVisualDescendants().OfType<TextBox>()).FirstOrDefault(b => b.IsEffectivelyVisible);
                    if (pending is null || actions.Pending != pending || actions.Comment != "Half a thought" || box?.Text != "Half a thought"
                        || fixtures!.Capture.Sent.Count(r => r.Method != "GET") != sent)
                    {
                        found.Add($"{when}: the comment is '{actions.Comment}', shown '{box?.Text}', for {actions.PendingSubject ?? "nothing"}");
                    }
                }
            },
            before: f => fixtures = f,
            startPage: SprintsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_strip_s_button_a_double_click_and_the_bar_s_links_work_with_the_mouse_and_with_enter()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                shell.NavigateTo(SprintsFeature.PageKey);
                await shell.WhenIdleAsync();
                await OpenAsync(window, shell, "pullrequest:4821", "workitem:4150");

                async Task Click(Control control, int times = 1)
                {
                    // A double click is two presses within the system's time for one. A busy machine can be slower than
                    // that, which makes them two single clicks: pressed again until the platform counts them.
                    var counted = 0;
                    void Count(object? sender, PointerPressedEventArgs e) => counted = e.ClickCount;
                    window.AddHandler(InputElement.PointerPressedEvent, Count, RoutingStrategies.Tunnel);
                    var at = Boxes.Of(control, window).Center;
                    for (var i = 0; i < 10 && counted < times; i++)
                    {
                        window.MouseDown(at, MouseButton.Left);
                        window.MouseUp(at, MouseButton.Left);
                    }

                    window.RemoveHandler(InputElement.PointerPressedEvent, Count);
                    Is(counted == times, $"{times} clicks counted as {counted}");
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                T Named<T>(string name)
                    where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

                void Is(bool ok, string what)
                {
                    if (!ok)
                    {
                        found.Add($"{what}: {shell.SidePane.Main.Tab?.Ref.ToString() ?? "no item"} in the main area on {shell.CurrentPageKey}");
                    }
                }

                await Click(Named<Button>("MoveButton"));
                Is(shell.SidePane.Main.Tab?.Ref.Id == "4150", "the strip's button");
                Is(AutomationProperties.GetName(Named<Button>("BackButton")) == "Back to Sprints", "the back link's name");
                await Click(Named<Button>("BackButton"));
                Is(!shell.SidePane.Main.IsShown, "the bar's back link");

                await Click(window.GetVisualDescendants().OfType<ItemTab>().Single(t => t.IsEffectivelyVisible && t.Label == "!4821"), times: 2);
                Is(shell.SidePane.Main.Tab?.Ref.Id == "4821", "a double click on a tab");
                Named<Button>("BackButton").Focus(NavigationMethod.Tab);
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                Is(!shell.SidePane.Main.IsShown, "Enter on the bar's back link");

                Named<Button>("MoveButton").Focus(NavigationMethod.Tab);
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                Is(shell.SidePane.Main.Tab?.Ref.Id == "4821", "Enter on the strip's button");
                Is(AutomationProperties.GetName(Named<Button>("ShowInButton")) == "Show in Pull requests", "the link's name");
                await Click(Named<Button>("ShowInButton"));
                Is(!shell.SidePane.Main.IsShown && shell.CurrentPageKey == PullRequestsFeature.PageKey && ((IPanePage)shell.CurrentPage!).Subject?.Ref.Id == "4821", "Show in Pull requests");
            },
            startPage: PullRequestsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_page_without_a_list_gives_the_item_the_keyboard_and_gets_its_layout_back()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await OpenAsync(window, shell, "help:" + HelpTopics.All[0].Id);

                // Settings has a tab beside; the Plan view has no selection, so nothing is beside.
                foreach (var page in (string[])["settings", SprintsFeature.PageKey])
                {
                    shell.NavigateTo(page);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    if (page != "settings" && !shell.StartAction("view:plan"))
                    {
                        found.Add("the Plan view did not show");
                    }

                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    var before = window.SideLayout;
                    shell.StartAction(ShellActions.OpenInMainActionName);
                    await Layouts.SettleAsync(window);
                    if (!shell.Panes.IsMainFocused || window.FocusManager?.GetFocusedElement() is not Visual keyboard
                        || !Part(window, "MainItem").IsVisualAncestorOf(keyboard))
                    {
                        found.Add($"{page}: the topic has not the keyboard: {shell.Panes.Focused}, {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                    }

                    if (Part(window, "Side").IsEffectivelyVisible != (page == "settings"))
                    {
                        found.Add($"{page}: the side pane {(page == "settings" ? "is not shown" : "shows nothing")}");
                    }

                    shell.SidePane.Main.Back();
                    await Layouts.SettleAsync(window);
                    if (window.SideLayout != before || !Part(window, "Side").IsEffectivelyVisible)
                    {
                        found.Add($"{page}: {window.SideLayout} after going back, {before} before");
                    }
                }
            },
            startPage: SprintsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    private static Control Part(MainWindow window, string name) => window.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);

    private static ScrollViewer Scroller(Control root) =>
        root.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 200);

    private static async Task OpenAsync(MainWindow window, MainWindowViewModel shell, params string[] items)
    {
        foreach (var item in items)
        {
            _ = shell.OpenBeside(new ItemRef(item[..item.IndexOf(':', StringComparison.Ordinal)], item[(item.IndexOf(':', StringComparison.Ordinal) + 1)..]))
                ?? throw new InvalidOperationException($"{item} did not open: {shell.Panes.Notice}");
            await shell.WhenIdleAsync();
        }

        await Layouts.SettleAsync(window);
    }
}
