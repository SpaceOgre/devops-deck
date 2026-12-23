using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Shared.Panes;

/// <summary>
/// The one footer of every pane page (<see cref="PaneFooterHints"/>): the chip names the focused pane and its subject,
/// the keys are the focused pane's, and the hide and show keys say what they would do.
/// </summary>
public class PaneFooterHintsTests
{
    [Test]
    public async Task The_list_shows_move_and_filter_keys_and_the_chip_names_the_selection()
    {
        var panes = new PaneFocus();
        using var hints = new PaneFooterHints(panes) { Subject = "!4821", HasFilter = true };

        await Assert.That(hints.ChipPane).IsEqualTo("List");
        await Assert.That(hints.ChipSubject).IsEqualTo("!4821");
        await Assert.That(hints.ShowsListKeys).IsTrue();
        await Assert.That(hints.ShowsFilterHint).IsTrue();
        await Assert.That(hints.ShowsLinkKeys).IsFalse();
        await Assert.That(hints.ShowsEsc).IsFalse();
        await Assert.That(hints.ShowsKindKeys).IsTrue();
        await Assert.That(hints.ListToggleText).IsEqualTo("hide list");
        await Assert.That(hints.ListToggleGiveWay).IsEqualTo(PaneFooterGiveWay.HideList);
        await Assert.That(hints.ShowsSideToggle).IsFalse();
    }

    [Test]
    public async Task The_detail_pane_shows_link_keys_and_esc_list_until_the_list_is_hidden()
    {
        var panes = new PaneFocus();
        using var hints = new PaneFooterHints(panes) { Subject = "!4821", HasFilter = true };
        var raised = new List<string?>();
        hints.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        panes.Focus(Pane.Detail);
        await Assert.That(raised).Contains(nameof(PaneFooterHints.ShowsLinkKeys));
        await Assert.That(hints.ShowsLinkKeys).IsTrue();
        await Assert.That(hints.ShowsFilterHint).IsFalse();
        await Assert.That(hints.EscText).IsEqualTo("list");

        panes.SetListHidden(true, Pane.Detail);
        await Assert.That(hints.ShowsEsc).IsFalse();
        await Assert.That(hints.ListToggleText).IsEqualTo("show list");
        await Assert.That(hints.ListToggleGiveWay).IsEqualTo(PaneFooterGiveWay.ShowList);
    }

    [Test]
    public async Task The_side_pane_names_its_tab_and_hides_the_selection_s_keys()
    {
        var panes = new PaneFocus { SideSubject = "Task 4150" };
        using var hints = new PaneFooterHints(panes) { Subject = "!4821" };

        await Assert.That(hints.ShowsSideToggle).IsTrue();
        await Assert.That(hints.SideToggleGiveWay).IsEqualTo(PaneFooterGiveWay.HideSide);

        panes.Follow(Pane.Side);
        await Assert.That(hints.ChipPane).IsEqualTo("Side");
        await Assert.That(hints.ChipSubject).IsEqualTo("Task 4150");
        await Assert.That(hints.ShowsSideKeys).IsTrue();
        await Assert.That(hints.ShowsKindKeys).IsFalse();
        await Assert.That(hints.EscText).IsEqualTo("back");

        panes.SetSideHidden(true, Pane.Detail);
        await Assert.That(hints.ShowsSideKeys).IsFalse();
        await Assert.That(hints.SideToggleText).IsEqualTo("show side");
        await Assert.That(hints.SideToggleGiveWay).IsEqualTo(PaneFooterGiveWay.ShowSide);
    }

    [Test]
    public async Task Hints_give_way_in_the_stated_order()
    {
        // Hide keys go first, the keys that bring a hidden pane back, move and Esc last, and the chip never.
        int[] order =
        [
            PaneFooterGiveWay.HideSide, PaneFooterGiveWay.HideList, PaneFooterGiveWay.Browser, PaneFooterGiveWay.Open,
            PaneFooterGiveWay.KindKeys, PaneFooterGiveWay.CloseTab, PaneFooterGiveWay.NextTab, PaneFooterGiveWay.Filter,
            PaneFooterGiveWay.Enter, PaneFooterGiveWay.Palette, PaneFooterGiveWay.ShowSide, PaneFooterGiveWay.ShowList,
            PaneFooterGiveWay.Move, PaneFooterGiveWay.Esc, PaneFooterGiveWay.Chip,
        ];

        await Assert.That(order).IsOrderedBy(x => x);
        await Assert.That(order.Distinct().Count()).IsEqualTo(order.Length);
    }

    [Test]
    public async Task Disposed_hints_stop_listening()
    {
        var panes = new PaneFocus();
        var hints = new PaneFooterHints(panes);
        var raised = 0;
        hints.PropertyChanged += (_, _) => raised++;
        hints.Dispose();

        panes.Focus(Pane.Detail);

        await Assert.That(raised).IsEqualTo(0);
    }

    [Test]
    public async Task An_item_in_the_main_area_is_the_chip_s_detail_with_its_own_keys_and_no_list_key()
    {
        var panes = new PaneFocus { SideSubject = "Story 4101", IsPageBeside = true };
        panes.Main = new MainItemFacts("Run 9132", [new FooterKey("R", "rerun")], Esc: null, HasLinks: true);
        panes.Focus(Pane.Detail);
        using var hints = new PaneFooterHints(panes);

        await Assert.That(hints.ChipPane).IsEqualTo("Detail");
        await Assert.That(hints.ChipSubject).IsEqualTo("Run 9132");
        await Assert.That(hints.EscText).IsEqualTo("back");
        await Assert.That(hints.ShowsCloseKey).IsTrue();
        await Assert.That(hints.ShowsLinkKeys).IsTrue();
        await Assert.That(hints.ShowsListToggle).IsFalse();
        await Assert.That(hints.SideKindKeys.Select(k => k.Text)).IsEquivalentTo(["rerun"]);

        // What Esc closes first in the item is said instead.
        panes.Main = panes.Main with { Esc = "stages" };
        await Assert.That(hints.EscText).IsEqualTo("stages");

        // The page's selection beside: its tab stays, so no Ctrl+W.
        panes.Focus(Pane.Side);
        await Assert.That(hints.ChipSubject).IsEqualTo("Story 4101");
        await Assert.That(hints.ShowsCloseKey).IsFalse();
        await Assert.That(panes.IsDetailFocused).IsTrue();
    }
}
