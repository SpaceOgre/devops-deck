using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using FileTreeView = DevOpsDeck.App.Features.PullRequests.FileTreeView;

namespace DevOpsDeck.App.UiTests.Features.MergeQueue;

/// <summary>
/// The Merge queue page in a real (headless) window, keys sent as a keyboard sends them: Ctrl+F and <c>/</c> stay the pull
/// request pane's in its file tree and diff (Ctrl+F finds in a diff shown, and is the filter's while the diff shows none), the queue drop-down keeps its own keys (and Esc there goes back to the row),
/// and the drop-down shows the chosen queue through a refresh that reorders and adds queues.
/// </summary>
public class MergeQueueKeysTests
{
    [Test]
    public async Task Ctrl_F_and_slash_in_the_panes_file_tree_or_diff_stay_there()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new MergeQueueViewModel(test.Services.Connection.Primary!, test.Services);
            var (window, view) = await ShowAsync(page);
            var search = view.FindControl<TextBox>("SearchBox")!;
            page.StartAction("select-pull-request:4821");
            await page.WhenLoadedAsync();
            page.StartAction("tab:files");
            await page.WhenLoadedAsync();
            page.StartAction("open-file:/src/Export/RetryBudget.cs");
            await page.WhenLoadedAsync();
            Layouts.Settle(window);

            // In the diff: "/" and Ctrl+F are not the page's; Ctrl+F opens the diff's find (Esc closes it, back in the diff).
            view.GetVisualDescendants().OfType<DiffView>().Single().Focus();
            window.KeyTextInput("/");
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var diffKept = !search.IsFocused && page.Panel.Detail.PullRequest.FileDiff.Find.IsFindOpen;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);

            // In the file tree: Ctrl+F goes to the tree's own filter box, not the page's.
            window.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, "f");
            Layouts.Settle(window);
            var tree = view.GetVisualDescendants().OfType<FileTreeView>().First(t => t.IsEffectivelyVisible);
            var inTree = IsIn(window, tree);
            window.KeyTextInput("/");
            Layouts.Settle(window);
            var slashKept = !search.IsFocused;
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var treeBox = window.FocusManager?.GetFocusedElement() is TextBox { Name: "FilterBox" };

            // In the list: Ctrl+F is the page's filter box.
            page.Panes.Focus(DevOpsDeck.App.Shared.Panes.Pane.List);
            Layouts.Settle(window);
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var listToSearch = search.IsFocused;
            window.Close();
            return (diffKept, inTree, slashKept, treeBox, listToSearch);
        });

        await Assert.That(seen.diffKept).IsTrue();
        await Assert.That(seen.inTree).IsTrue();
        await Assert.That(seen.slashKept).IsTrue();
        await Assert.That(seen.treeBox).IsTrue();
        await Assert.That(seen.listToSearch).IsTrue();
    }

    [Test]
    public async Task Ctrl_F_finds_in_a_diff_shown_and_filters_the_list_while_the_diff_shows_none()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new MergeQueueViewModel(test.Services.Connection.Primary!, test.Services);
            var (window, view) = await ShowAsync(page);
            var search = view.FindControl<TextBox>("SearchBox")!;
            var pullRequest = page.Panel.Detail.PullRequest;
            page.StartAction("select-pull-request:4821");
            await page.WhenLoadedAsync();
            page.StartAction("tab:files");
            await page.WhenLoadedAsync();

            // A diff shown, the keys in its header (its Back button), the detail pane focused: the diff's find.
            page.StartAction("open-file:/src/Export/RetryBudget.cs");
            await page.WhenLoadedAsync();
            Layouts.Settle(window);
            page.Panes.Focus(DevOpsDeck.App.Shared.Panes.Pane.Detail);
            HeaderButton(view).Focus(NavigationMethod.Tab);
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var shownFinds = pullRequest.FileDiff.Find.IsFindOpen && !search.IsFocused;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);

            // A binary file: no diff shown. The same keys go to the page's filter box.
            page.StartAction("open-file:/docs/images/retry-budget-states.png");
            await page.WhenLoadedAsync();
            Layouts.Settle(window);
            var notShown = pullRequest.IsDiffOpen && !pullRequest.FileDiff.IsShown;
            page.Panes.Focus(DevOpsDeck.App.Shared.Panes.Pane.Detail);
            HeaderButton(view).Focus(NavigationMethod.Tab);
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var noneFilters = search.IsFocused && !pullRequest.FileDiff.Find.IsFindOpen;
            window.Close();
            return (shownFinds, notShown, noneFilters);
        });

        await Assert.That(seen.shownFinds).IsTrue();
        await Assert.That(seen.notShown).IsTrue();
        await Assert.That(seen.noneFilters).IsTrue();
    }

    [Test]
    public async Task The_queue_drop_down_keeps_its_keys_and_Esc_goes_back_to_the_row()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new MergeQueueViewModel(test.Services.Connection.Primary!, test.Services);
            var (window, view) = await ShowAsync(page);
            var picker = view.FindControl<ComboBox>("QueuePicker")!;
            var selected = page.Panel.Detail.Selected;
            picker.Focus();
            Layouts.Settle(window);

            // j, k and Enter's neighbours are the drop-down's, not the list's; Down chooses the next queue.
            window.KeyPress(Key.J, RawInputModifiers.None, PhysicalKey.J, "j");
            window.KeyPress(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Layouts.Settle(window);
            var chosen = page.Panel.SelectedQueue.Key;
            var sameRow = ReferenceEquals(page.Panel.Detail.Selected, selected);
            var noDialog = test.Services.Actions.IsConfirming;

            // Alt+Down opens it, Esc closes it (and stays in it), Esc again goes back to the selected row.
            window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
            Layouts.Settle(window);
            var opened = picker.IsDropDownOpen;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var closed = !picker.IsDropDownOpen;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var onRow = window.FocusManager?.GetFocusedElement() is ListBoxItem;
            window.Close();
            return (chosen, sameRow, noDialog, opened, closed, onRow);
        });

        await Assert.That(seen.chosen).IsEqualTo("billing-web → main");
        await Assert.That(seen.sameRow).IsTrue();
        await Assert.That(seen.noDialog).IsFalse();
        await Assert.That(seen.opened).IsTrue();
        await Assert.That(seen.closed).IsTrue();
        await Assert.That(seen.onRow).IsTrue();
    }

    [Test]
    public async Task The_drop_down_shows_the_chosen_queue_through_a_refresh_that_reorders_and_adds_queues()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new MergeQueueViewModel(test.Services.Connection.Primary!, test.Services);
            var (window, view) = await ShowAsync(page);
            var picker = view.FindControl<ComboBox>("QueuePicker")!;
            page.StartAction("queue:orders-api → main");
            Layouts.Settle(window);

            // A refresh adds a queue before the chosen one (the choices move under the bound box), and something writes
            // another choice back while they move, as a ComboBox can.
            var writtenBack = 0;
            page.Panel.Queues.CollectionChanged += (_, _) =>
            {
                writtenBack++;
                page.Panel.SelectedQueue = page.Panel.Queues[0];
            };
            fixtures.Capture.MapBody = (uri, body) => uri.Contains("searchCriteria.status=active", StringComparison.OrdinalIgnoreCase)
                ? body.Replace("\"refs/heads/release/2026.12\"", "\"refs/heads/aaa/2026.12\"", StringComparison.Ordinal)
                : body;
            var parked = await page.Panel.Lists!.Source.ParkedAsync();
            var refreshed = page.Panel.Lists.Source.ParkedAsync(parked.Number);
            page.Panel.Lists.Source.RefreshNow();
            await refreshed;
            Layouts.Settle(window);

            var result = (
                writtenBack,
                choice: page.Panel.SelectedQueue.Key,
                box: (picker.SelectedItem as MergeQueueChoice)?.Key,
                groups: page.Panel.Groups.Select(g => g.Title).ToList(),
                choices: page.Panel.Queues.Select(q => q.Key).ToList());
            window.Close();
            return result;
        });

        await Assert.That(seen.writtenBack).IsGreaterThan(0);
        await Assert.That(seen.choice).IsEqualTo("orders-api → main");
        await Assert.That(seen.box).IsEqualTo("orders-api → main");
        await Assert.That(seen.groups).IsEquivalentTo(["orders-api → main"]);
        await Assert.That(seen.choices.IndexOf("orders-api → main")).IsGreaterThan(seen.choices.IndexOf("orders-api → aaa/2026.12"));
    }

    private static async Task<(Window Window, MergeQueueView View)> ShowAsync(MergeQueueViewModel page)
    {
        var view = new MergeQueueView { DataContext = page };
        var window = new Window { Width = 1440, Height = 900, Content = view };
        window.Show();
        page.OnShown();
        await page.WhenLoadedAsync();
        Layouts.Settle(window);
        return (window, view);
    }

    private static Button HeaderButton(MergeQueueView view) =>
        view.GetVisualDescendants().OfType<DevOpsDeck.App.Features.PullRequests.FileDiffView>().Single(v => v.IsEffectivelyVisible)
            .GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.IsEnabled);

    private static bool IsIn(Window window, Visual container) =>
        window.FocusManager?.GetFocusedElement() is Visual focused && (ReferenceEquals(focused, container) || focused.GetVisualAncestors().Contains(container));
}
