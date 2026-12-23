using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Shared.Items;

/// <summary>
/// A side tab moved to the main area and back (<see cref="MainItemViewModel"/>): what stands beside it, the steps back,
/// closing, the cap, and that nothing shown is shown (read) again.
/// </summary>
public class MainItemViewModelTests
{
    [Test]
    public async Task A_moved_item_takes_the_main_area_and_the_page_s_selection_is_the_first_tab_beside()
    {
        var (panes, side, page) = Create("a", "b", "c");
        side.Activate(side.Tabs[1]);
        var b = side.Tabs[1];

        side.ToggleMain();

        await Assert.That(side.Main.Active).IsSameReferenceAs(b);
        await Assert.That(Strip(side)).IsEquivalentTo(["Row 1", "a", "c"], CollectionOrdering.Matching);
        await Assert.That(side.IsSelectionShown).IsTrue();
        await Assert.That(side.ShowsSelection).IsTrue();
        await Assert.That(side.Active).IsNull();
        await Assert.That(panes.IsMainFocused).IsTrue();
        await Assert.That(panes.Main!.Name).IsEqualTo("item b");
        await Assert.That(panes.SideSubject).IsEqualTo("Row 1");
        await Assert.That(side.Main.BackText).IsEqualTo("Sprints");

        // The row is the user's own from now on, so a new first row does not replace it.
        await Assert.That(page.Claimed).IsEqualTo(1);
        await Assert.That(side.KeyMap().BackTo).IsEqualTo("Sprints");
    }

    [Test]
    public async Task Close_others_on_the_item_s_own_tab_closes_those_beside_and_keeps_it_in_the_main_area()
    {
        var (panes, side, _) = Create("a", "b", "c");
        side.IsStage = true;
        side.Activate(side.Tabs[0]);
        side.ToggleMain();
        side.Activate(side.Tabs.Single(t => t.Tab.Ref.Id == "b"));
        panes.Focus(Pane.Side);
        side.ToggleMain();
        var main = side.Main.Active!;
        await Assert.That(main.Tab.Ref.Id).IsEqualTo("b");
        side.Activate(side.Tabs[0]);
        panes.Focus(Pane.Side);

        main.CloseOthersCommand.Execute(null);

        await Assert.That(side.Main.Active).IsSameReferenceAs(main);
        await Assert.That(side.Tabs).IsEmpty();
        await Assert.That(Strip(side)).IsEquivalentTo(["b", "Row 1"], CollectionOrdering.Matching);
        await Assert.That(panes.IsMainFocused).IsTrue();

        // The item that had the main area before is gone with them: back is the page.
        await Assert.That(side.Main.BackText).IsEqualTo("Sprints");
        await Assert.That(side.Main.BackName).IsEqualTo("Back to Sprints");
        side.BackFromMain();
        await Assert.That(side.Main.IsShown).IsFalse();
        await Assert.That(Ids(side)).IsEquivalentTo(["b"]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Back_puts_the_order_the_shown_tab_and_the_focus_back_and_shows_nothing_again(bool narrow)
    {
        var (panes, side, _) = Create("a", "b", "c");
        side.IsStage = narrow;
        side.Activate(side.Tabs[1]);
        var b = Tab(side, 1);
        panes.Focus(Pane.Side);
        var (shown, hidden) = (b.Shown, b.Hidden);
        var strip = Strip(side);

        side.ToggleMain();
        side.BackFromMain();

        await Assert.That(Ids(side)).IsEquivalentTo(["a", "b", "c"], CollectionOrdering.Matching);
        await Assert.That(Strip(side)).IsEquivalentTo(strip, CollectionOrdering.Matching);
        await Assert.That(side.ActiveTab).IsSameReferenceAs(b);
        await Assert.That(side.Main.IsShown).IsFalse();
        await Assert.That(panes.Main).IsNull();
        await Assert.That(panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(panes.SideReturn).IsEqualTo(Pane.List);
        await Assert.That((b.Shown, b.Hidden)).IsEqualTo((shown, hidden));
        await Assert.That(b.Disposed).IsFalse();
    }

    [Test]
    public async Task Two_steps_go_back_one_at_a_time_and_a_tab_opened_meanwhile_stays_at_the_end()
    {
        var (panes, side, _) = Create("a", "b", "c");
        side.Activate(side.Tabs[0]);
        side.ToggleMain();
        side.Activate(side.Tabs[1]); // c
        panes.Focus(Pane.Side);
        side.ToggleMain();

        // The item before stands before the selection, and is what is seen beside.
        await Assert.That(side.Main.Tab!.Ref.Id).IsEqualTo("c");
        await Assert.That(Strip(side)).IsEquivalentTo(["a", "Row 1", "b"], CollectionOrdering.Matching);
        await Assert.That(side.ActiveTab!.Ref.Id).IsEqualTo("a");
        await Assert.That(side.Main.BackText).IsEqualTo("item a");
        side.Open(new FakeTab("item", "d"), null);

        side.BackFromMain();
        await Assert.That(side.Main.Tab!.Ref.Id).IsEqualTo("a");
        await Assert.That(Strip(side)).IsEquivalentTo(["Row 1", "b", "c", "d"], CollectionOrdering.Matching);
        await Assert.That(side.ActiveTab!.Ref.Id).IsEqualTo("c");
        await Assert.That(panes.Focused).IsEqualTo(Pane.Side);

        side.BackFromMain();
        await Assert.That(side.Main.IsShown).IsFalse();
        await Assert.That(Ids(side)).IsEquivalentTo(["a", "b", "c", "d"], CollectionOrdering.Matching);
        await Assert.That(side.ActiveTab!.Ref.Id).IsEqualTo("a");
    }

    [Test]
    public async Task Leaving_goes_back_through_every_step_at_once()
    {
        var (_, side, _) = Create("a", "b", "c");
        side.Main.Move(side.Tabs[0]);
        side.Main.Move(side.Tabs[1]);

        side.Main.Leave();

        await Assert.That(side.Main.IsShown).IsFalse();
        await Assert.That(Ids(side)).IsEquivalentTo(["a", "b", "c"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task With_nothing_selected_there_is_no_selection_tab_and_the_next_item_is_shown()
    {
        var (_, side, page) = Create("a", "b");
        page.Subject = null;
        side.Activate(side.Tabs[0]);

        side.ToggleMain();

        await Assert.That(Strip(side)).IsEquivalentTo(["b"]);
        await Assert.That(side.ActiveTab!.Ref.Id).IsEqualTo("b");

        // The only tab: nothing beside at all.
        side.CloseActive();
        side.Close(side.Tabs[0]);
        await Assert.That(side.HasTabs).IsFalse();
        await Assert.That(side.Main.IsShown).IsFalse();
    }

    [Test]
    public async Task Closing_the_item_in_the_main_area_goes_back_one_step_and_closes_it()
    {
        var (panes, side, _) = Create("a", "b");
        var a = Tab(side, 0);
        side.Main.Move(side.Tabs[0]);
        side.Main.Move(side.Tabs[0]); // b, over a
        var b = (FakeTab)side.Main.Tab!;

        side.CloseActive();
        await Assert.That(b.Disposed).IsTrue();
        await Assert.That(side.Main.Tab).IsSameReferenceAs(a);

        panes.Focus(Pane.Detail);
        side.CloseActive();
        await Assert.That(a.Disposed).IsTrue();
        await Assert.That(side.Main.IsShown).IsFalse();
        await Assert.That(side.HasTabs).IsFalse();
        await Assert.That(panes.IsSideFocused).IsFalse();
    }

    [Test]
    public async Task Closing_an_item_that_had_the_main_area_before_takes_its_step_away()
    {
        var (_, side, _) = Create("a", "b", "c");
        side.Main.Move(side.Tabs[0]);
        side.Main.Move(side.Tabs[0]); // b, over a
        side.Close(side.Tabs.Single(t => t.Tab.Ref.Id == "a"));

        await Assert.That(side.Main.Tab!.Ref.Id).IsEqualTo("b");
        await Assert.That(side.Main.BackText).IsEqualTo("Sprints");
        side.BackFromMain();
        await Assert.That(side.Main.IsShown).IsFalse();
        await Assert.That(Ids(side)).IsEquivalentTo(["b", "c"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_cap_counts_the_item_in_the_main_area_and_never_closes_it()
    {
        var (_, side, _) = Create([.. Enumerable.Range(1, SidePaneViewModel.MaxTabs).Select(i => $"{i}")]);
        side.Main.Move(side.Tabs[0]);
        var main = (FakeTab)side.Main.Tab!;

        side.Open(new FakeTab("item", "9"), null);
        await Assert.That(side.Tabs.Count).IsEqualTo(SidePaneViewModel.MaxTabs - 1);

        side.CloseAll();
        await Assert.That(main.Disposed).IsFalse();
        await Assert.That(side.Main.Tab).IsSameReferenceAs(main);
        await Assert.That(side.IsSelectionShown).IsTrue();
    }

    [Test]
    public async Task Ctrl_Tab_goes_round_the_strip_the_selection_too_and_in_a_narrow_window_the_item_in_the_main_area()
    {
        var (panes, side, _) = Create("a", "b");
        side.Main.Move(side.Tabs[0]);

        await Assert.That(side.MoveTab(1)).IsEqualTo(Pane.Side);
        await Assert.That(side.ActiveTab!.Ref.Id).IsEqualTo("b");
        await Assert.That(side.MoveTab(1)).IsEqualTo(Pane.Side);
        await Assert.That(side.IsSelectionShown).IsTrue();

        side.IsStage = true;
        panes.Focus(Pane.Side);
        await Assert.That(Strip(side)).IsEquivalentTo(["a", "Row 1", "b"], CollectionOrdering.Matching);
        await Assert.That(side.MoveTab(-1)).IsEqualTo(Pane.Detail);
    }

    [Test]
    public async Task The_selection_beside_answers_with_the_page_s_keys_and_shift_z_on_it_shows_the_page_again()
    {
        var (panes, side, page) = Create("a");
        panes.PageKeys = () => new PaneKeyMap("Row 1", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds);
        side.Main.Move(side.Tabs[0]);
        panes.Focus(Pane.Side);

        await Assert.That(side.Keys!.IsSelection).IsTrue();
        await Assert.That(side.Keys.Kind).IsSameReferenceAs(WorkItemKeyboard.Kind);
        await Assert.That(side.StartAction("open")).IsTrue();
        await Assert.That(page.Started).IsEquivalentTo(["open"]);
        await Assert.That(panes.IsDetailFocused).IsTrue();

        side.ToggleMain();
        await Assert.That(side.Main.IsShown).IsFalse();
    }

    [Test]
    public async Task A_selection_that_goes_takes_its_tab_with_it_and_one_that_comes_brings_it()
    {
        var (_, side, page) = Create("a", "b");
        side.Main.Move(side.Tabs[0]);

        page.Subject = null;
        await Assert.That(Strip(side)).IsEquivalentTo(["b"]);
        await Assert.That(side.ActiveTab!.Ref.Id).IsEqualTo("b");

        page.Subject = new FakeRow("Row 2");
        await Assert.That(Strip(side)).IsEquivalentTo(["Row 2", "b"], CollectionOrdering.Matching);
        await Assert.That(side.ActiveTab!.Ref.Id).IsEqualTo("b");
    }

    [Test]
    public async Task Opening_the_item_in_the_main_area_again_focuses_it()
    {
        var (panes, side, _) = Create("a", "b");
        side.Main.Move(side.Tabs[0]);
        panes.Focus(Pane.Side);
        var again = new FakeTab("item", "a");

        await Assert.That(side.Open(again, null)).IsSameReferenceAs(side.Main.Tab);
        await Assert.That(again.Disposed).IsTrue();
        await Assert.That(panes.IsMainFocused).IsTrue();
        await Assert.That(side.Tabs.Count).IsEqualTo(1);
    }

    // A page with Row 1 selected and an item open beside per id, the list focused.
    private static (PaneFocus Panes, SidePaneViewModel Side, FakeRowPage Page) Create(params string[] ids)
    {
        var panes = new PaneFocus();
        var page = new FakeRowPage(panes) { Subject = new FakeRow("Row 1") };
        var side = new SidePaneViewModel(panes, () => page, MyWorkKeyboard.Kinds);
        panes.Side = side;
        side.Main.PageTitle = () => "Sprints";
        side.PageShown();
        foreach (var id in ids)
        {
            side.Open(new FakeTab("item", id), null, focus: false);
        }

        return (panes, side, page);
    }

    private static FakeTab Tab(SidePaneViewModel side, int at) => (FakeTab)side.Tabs[at].Tab;

    private static string[] Ids(SidePaneViewModel side) => [.. side.Tabs.Select(t => t.Tab.Ref.Id)];

    private static string[] Strip(SidePaneViewModel side) => [.. side.StripTabs.Select(t => t.Label)];
}
