using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Shared.Panes;

/// <summary>A page's views (<see cref="PageViews"/>): the router's Ctrl+1 to Ctrl+3 and what choosing one does.</summary>
public class PageViewsTests
{
    private static readonly (Key Key, int View)[] _viewKeys =
        [(Key.D1, 1), (Key.D2, 2), (Key.D3, 3), (Key.NumPad1, 1), (Key.NumPad2, 2), (Key.NumPad3, 3)];

    private static PaneKeyMap Map(int views, bool side, bool noList = false) => new("Subject 1", PipelineKeyboard.Kind, [PipelineKeyboard.Kind])
    {
        Side = side ? new SideKeyMap("Side 1", PipelineKeyboard.Kind, [PipelineKeyboard.Kind]) : null,
        ViewCount = views,
        NoList = noList,
    };

    [Test]
    public async Task Ctrl_and_a_digit_choose_a_view_in_every_pane()
    {
        foreach (var pane in Enum.GetValues<Pane>())
        {
            foreach (var (key, view) in _viewKeys)
            {
                var route = PaneKeys.Route(pane, key, KeyModifiers.Control, Map(3, side: true));
                await Assert.That((route.Kind, route.Delta)).IsEqualTo((KeyRouteKind.ChooseView, view));
            }
        }

        // With nothing selected too.
        var empty = new PaneKeyMap(null, null, []) { ViewCount = 2 };
        await Assert.That(PaneKeys.Route(Pane.List, Key.D2, KeyModifiers.Control, empty).Kind).IsEqualTo(KeyRouteKind.ChooseView);
    }

    [Test]
    public async Task A_page_without_views_leaves_the_keys_and_so_does_a_number_past_the_last_view()
    {
        foreach (var pane in Enum.GetValues<Pane>())
        {
            foreach (var (key, view) in _viewKeys)
            {
                await Assert.That(PaneKeys.Route(pane, key, KeyModifiers.Control, Map(0, side: true)).Kind).IsEqualTo(KeyRouteKind.None);
                await Assert.That(PaneKeys.Route(pane, key, KeyModifiers.Control, Map(2, side: true)).Kind)
                    .IsEqualTo(view <= 2 ? KeyRouteKind.ChooseView : KeyRouteKind.None);
            }
        }

        await Assert.That(PaneKeys.Route(Pane.Detail, Key.D1, KeyModifiers.Control, Map(0, side: false, noList: true)).Kind).IsEqualTo(KeyRouteKind.None);
    }

    [Test]
    public async Task A_digit_without_ctrl_alone_stays_the_panes_tab_key()
    {
        foreach (var modifiers in new[] { KeyModifiers.None, KeyModifiers.Control | KeyModifiers.Alt, KeyModifiers.Control | KeyModifiers.Shift, KeyModifiers.Alt })
        {
            await Assert.That(PaneKeys.ViewFor(Key.D1, modifiers)).IsEqualTo(0);
        }

        var one = PaneKeys.Route(Pane.Detail, Key.D1, KeyModifiers.None, Map(2, side: false));
        await Assert.That((one.Kind, one.Name)).IsEqualTo((KeyRouteKind.Action, RunPaneTabs.ActionName(RunPaneTab.Stages)));
        await Assert.That(PaneKeys.ViewFor(Key.D4, KeyModifiers.Control)).IsEqualTo(0);
    }

    [Test]
    public async Task Choosing_shows_the_view_marks_its_tab_and_focuses_the_lists_rows()
    {
        var panes = new PaneFocus();
        panes.Focus(Pane.Detail);
        var shown = new List<int>();
        var toRows = new List<(Pane Pane, bool Rows, bool WithoutRing)>();
        panes.FocusMoved += (_, pane) => toRows.Add((pane, panes.MovesToRows, panes.MovedWithoutRing));
        PageViews views = null!;
        views = new PageViews(
            panes,
            i =>
            {
                shown.Add(i);
                views.Select(i);
            },
            "Sprints", "Backlog", "Plan");

        await Assert.That(views.Tabs.Select(t => (t.Name, t.Shortcut))).IsEquivalentTo(
            [("Sprints", "Ctrl+1"), ("Backlog", "Ctrl+2"), ("Plan", "Ctrl+3")], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(views.Choose(2)).IsTrue();
        views.Tabs[2].ClickCommand.Execute(null);

        await Assert.That(shown).IsEquivalentTo([1, 2], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(views.Tabs.Select(t => t.IsSelected)).IsEquivalentTo([false, false, true], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(toRows).IsEquivalentTo([(Pane.List, true, false), (Pane.List, true, true)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(panes.MovesToRows).IsFalse();
        await Assert.That(views.Choose(0)).IsFalse();
        await Assert.That(views.Choose(4)).IsFalse();
        await Assert.That(shown.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_page_has_at_most_three_views() =>
        await Assert.That(() => new PageViews(new PaneFocus(), _ => { }, "a", "b", "c", "d")).Throws<ArgumentOutOfRangeException>();
}
