using Avalonia.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Shared.Panes;

/// <summary>
/// A page without a list (<see cref="PaneKeyMap.NoList"/>, <see cref="PaneFocus.HasList"/>: Settings): while it has the
/// focus only the side pane's keys are the router's, every other key stays the page's own controls'; in the side pane
/// every key means what it means elsewhere and the way back is the page; the footer shows only what applies.
/// </summary>
public class PageWithoutListKeysTests
{
    private static readonly SideKeyMap _side = new("Deploy targets and deploying", null, []);

    private static PaneKeyMap Map(bool withSide = true) =>
        new("Settings", null, []) { NoList = true, Side = withSide ? _side : null };

    [Test]
    public async Task On_the_page_only_the_side_panes_keys_are_routed()
    {
        var map = Map();

        await Assert.That(PaneKeys.Route(Pane.Detail, Key.L, KeyModifiers.None, map)).IsEqualTo(new KeyRoute(KeyRouteKind.FocusPane, Pane: Pane.Side));
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.F6, KeyModifiers.None, map)).IsEqualTo(new KeyRoute(KeyRouteKind.FocusPane, Pane: Pane.Side));
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.Tab, KeyModifiers.Control, map).Kind).IsEqualTo(KeyRouteKind.MoveTab);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.B, KeyModifiers.Control | KeyModifiers.Alt, map).Kind).IsEqualTo(KeyRouteKind.ToggleSide);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.W, KeyModifiers.Control, map).Kind).IsEqualTo(KeyRouteKind.Refused);

        // The page's own: j/k, the arrows, Enter, Esc, h, Ctrl+B, Ctrl+C, letters.
        foreach (var (key, modifiers) in new[]
        {
            (Key.J, KeyModifiers.None), (Key.K, KeyModifiers.None), (Key.Down, KeyModifiers.None), (Key.Up, KeyModifiers.None),
            (Key.Left, KeyModifiers.None), (Key.Right, KeyModifiers.None), (Key.Enter, KeyModifiers.None), (Key.Enter, KeyModifiers.Shift),
            (Key.Escape, KeyModifiers.None), (Key.H, KeyModifiers.None), (Key.B, KeyModifiers.Control), (Key.C, KeyModifiers.Control),
            (Key.C, KeyModifiers.Control | KeyModifiers.Shift), (Key.O, KeyModifiers.None), (Key.A, KeyModifiers.None),
        })
        {
            await Assert.That(PaneKeys.Route(Pane.Detail, key, modifiers, map)).IsEqualTo(KeyRoute.None);
        }
    }

    [Test]
    public async Task Without_a_tab_beside_no_key_is_routed_on_the_page()
    {
        var map = Map(withSide: false);

        await Assert.That(PaneKeys.Route(Pane.Detail, Key.L, KeyModifiers.None, map)).IsEqualTo(KeyRoute.None);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.F6, KeyModifiers.None, map)).IsEqualTo(KeyRoute.None);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.W, KeyModifiers.Control, map)).IsEqualTo(KeyRoute.None);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.B, KeyModifiers.Control | KeyModifiers.Alt, map)).IsEqualTo(KeyRoute.None);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.Tab, KeyModifiers.Control, map)).IsEqualTo(KeyRoute.None);
    }

    [Test]
    public async Task In_the_side_pane_the_keys_go_back_to_the_page_never_to_a_list()
    {
        var map = Map() with { Side = _side with { ReturnTo = Pane.Detail } };

        await Assert.That(PaneKeys.Route(Pane.Side, Key.Escape, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.H, KeyModifiers.None, map)).IsEqualTo(new KeyRoute(KeyRouteKind.FocusPane, Pane: Pane.Detail));
        await Assert.That(PaneKeys.Route(Pane.Side, Key.F6, KeyModifiers.None, map)).IsEqualTo(new KeyRoute(KeyRouteKind.FocusPane, Pane: Pane.Detail));
        await Assert.That(PaneKeys.Route(Pane.Side, Key.J, KeyModifiers.None, map)).IsEqualTo(new KeyRoute(KeyRouteKind.MoveLink, Delta: 1));
        await Assert.That(PaneKeys.Route(Pane.Side, Key.C, KeyModifiers.Control, map).Kind).IsEqualTo(KeyRouteKind.Copy);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.W, KeyModifiers.Control, map).Kind).IsEqualTo(KeyRouteKind.CloseTab);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.B, KeyModifiers.Control, map)).IsEqualTo(KeyRoute.None);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.B, KeyModifiers.Control | KeyModifiers.Alt, map))
            .IsEqualTo(new KeyRoute(KeyRouteKind.ToggleSide, Pane: Pane.Detail));
    }

    [Test]
    public async Task The_focus_never_goes_to_a_list_the_page_does_not_have()
    {
        var panes = new PaneFocus { HasList = false };
        panes.Reset();
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);
        await Assert.That(panes.PaneName).IsEqualTo("Page");

        panes.Focus(Pane.List);
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);
        panes.Focus(Pane.Side);
        await Assert.That(panes.FocusAfterHide(Pane.Side, selected: false)).IsEqualTo(Pane.Detail);

        panes.HasList = true;
        panes.Reset();
        await Assert.That(panes.Focused).IsEqualTo(Pane.List);
    }

    [Test]
    public async Task The_footer_shows_no_list_link_or_open_keys_on_the_page_and_the_side_panes_in_it()
    {
        var panes = new PaneFocus { HasList = false, SideSubject = "Deploy targets and deploying" };
        panes.Reset();
        using var hints = new PaneFooterHints(panes) { Subject = "Settings" };

        await Assert.That(hints.ChipPane).IsEqualTo("Page");
        await Assert.That(hints.ShowsListKeys).IsFalse();
        await Assert.That(hints.ShowsLinkKeys).IsFalse();
        await Assert.That(hints.ShowsEsc).IsFalse();
        await Assert.That(hints.ShowsOpen).IsFalse();
        await Assert.That(hints.ShowsListToggle).IsFalse();
        await Assert.That(hints.ShowsSideToggle).IsTrue();

        panes.Focus(Pane.Side);
        await Assert.That(hints.ChipPane).IsEqualTo("Side");
        await Assert.That(hints.ShowsLinkKeys).IsTrue();
        await Assert.That(hints.ShowsSideKeys).IsTrue();
        await Assert.That(hints.EscText).IsEqualTo("back");
        await Assert.That(hints.ShowsListToggle).IsFalse();
    }
}
