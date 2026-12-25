using Avalonia.Input;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Shared.Panes;

public class PaneKeysTests
{
    private static readonly KeyModifiers[] _modifiers =
        [KeyModifiers.None, KeyModifiers.Shift, KeyModifiers.Control, KeyModifiers.Control | KeyModifiers.Shift, KeyModifiers.Alt,
        KeyModifiers.Control | KeyModifiers.Alt];

    private static readonly (Key Key, KeyModifiers Modifiers)[] _routerKeys =
    [
        (Key.J, KeyModifiers.None), (Key.K, KeyModifiers.None), (Key.Down, KeyModifiers.None), (Key.Up, KeyModifiers.None),
        (Key.Enter, KeyModifiers.None), (Key.Enter, KeyModifiers.Shift), (Key.Escape, KeyModifiers.None),
        (Key.H, KeyModifiers.None), (Key.L, KeyModifiers.None), (Key.F6, KeyModifiers.None), (Key.F6, KeyModifiers.Shift),
        (Key.C, KeyModifiers.Control), (Key.C, KeyModifiers.Control | KeyModifiers.Shift),
        (Key.Tab, KeyModifiers.Control), (Key.Tab, KeyModifiers.Control | KeyModifiers.Shift),
        (Key.PageDown, KeyModifiers.Control), (Key.PageUp, KeyModifiers.Control), (Key.W, KeyModifiers.Control),
        (Key.B, KeyModifiers.Control), (Key.B, KeyModifiers.Control | KeyModifiers.Alt),
        (Key.Left, KeyModifiers.None), (Key.Right, KeyModifiers.None),
    ];

    private static readonly bool[] _withAndWithoutSide = [false, true];

    // Home with a selection of one kind and, when there is a side pane, a tab of another kind in it.
    // In a narrow window (stage) the side pane's tabs are drawn over the detail pane, after the selection's tab.
    private static PaneKeyMap Home(KeyKind selected, KeyKind? beside, bool stage = false) => new("Subject 1", selected, MyWorkKeyboard.Kinds)
    {
        Side = beside is null ? null : new SideKeyMap("Side 1", beside, MyWorkKeyboard.Kinds) { Stage = stage },
    };

    public static IEnumerable<Func<(int Kind, Pane Pane, bool HasSide, bool Stage)>> KindsAndPanes() =>
        from kind in Enumerable.Range(0, MyWorkKeyboard.Kinds.Count)
        from pane in Enum.GetValues<Pane>()
        from hasSide in _withAndWithoutSide
        from stage in _withAndWithoutSide
        where (hasSide || pane != Pane.Side) && (hasSide || !stage)
        select (Func<(int, Pane, bool, bool)>)(() => (kind, pane, hasSide, stage));

    [Test]
    [MethodDataSource(nameof(KindsAndPanes))]
    public async Task No_key_falls_through_to_another_kind_in_any_pane(int kind, Pane pane, bool hasSide, bool stage)
    {
        var kinds = MyWorkKeyboard.Kinds;
        var beside = hasSide ? kinds[(kind + 1) % kinds.Count] : null;
        var map = Home(kinds[kind], beside, stage);

        // The keys act on the focused pane's subject: the selection in the list and the detail pane, the tab beside.
        var selected = pane == Pane.Side ? beside! : kinds[kind];
        var subject = pane == Pane.Side ? "Side 1" : "Subject 1";
        foreach (var key in Enum.GetValues<Key>().Distinct())
        {
            foreach (var modifiers in _modifiers)
            {
                var route = PaneKeys.Route(pane, key, modifiers, map);
                var own = selected.ActionFor(key, modifiers);
                var other = kinds.Any(k => !ReferenceEquals(k, selected) && k.ActionFor(key, modifiers) is not null);
                if (route.Kind == KeyRouteKind.Action)
                {
                    // An action is always the focused subject's own.
                    await Assert.That(route.Name).IsEqualTo(own);
                }
                else if ((key, modifiers) == (Key.W, KeyModifiers.Control))
                {
                    var expected = pane == Pane.Side ? KeyRouteKind.CloseTab : hasSide ? KeyRouteKind.Refused : KeyRouteKind.None;
                    await Assert.That(route.Kind).IsEqualTo(expected);
                    if (expected == KeyRouteKind.Refused)
                    {
                        await Assert.That(route.Notice).Contains(stage ? "on the selection's tab (Subject 1)" : "closes the side pane's tab (Side 1)");
                    }
                }
                else if ((key, modifiers) == (Key.Z, KeyModifiers.Shift))
                {
                    // Shift+Z moves the shown tab to the main area, from any pane; not the selection's tab of a narrow window.
                    await Assert.That(route.Kind).IsEqualTo(!hasSide || (stage && pane != Pane.Side) ? KeyRouteKind.Refused : KeyRouteKind.ToggleMain);
                }
                else if ((key, modifiers) == (Key.B, KeyModifiers.Control | KeyModifiers.Alt))
                {
                    // Ctrl+Alt+B hides or shows the side pane; without one it says there is none.
                    await Assert.That(route.Kind).IsEqualTo(hasSide ? KeyRouteKind.ToggleSide : KeyRouteKind.Refused);
                }
                else if (PaneKeys.RowMoveFor(key, modifiers) != 0 && pane != Pane.Side)
                {
                    // Alt with an arrow, Home or End moves the selected row's place (the page says whether it has one).
                    await Assert.That(route.Kind).IsEqualTo(KeyRouteKind.MoveRow);
                }
                else if (_routerKeys.Contains((key, modifiers)))
                {
                    await Assert.That(route.Kind).IsNotEqualTo(KeyRouteKind.Refused);
                }
                else if (own is null && other)
                {
                    await Assert.That(route.Kind).IsEqualTo(KeyRouteKind.Refused);
                    await Assert.That(route.Notice).Contains($"does nothing on {subject}");
                }
                else if (own is not null && pane == Pane.List && selected.ListNotice?.Invoke(own) is { } listNotice)
                {
                    // A key that acts on the detail pane's cursor (Q) says where to go instead of acting from the list.
                    await Assert.That(route).IsEqualTo(new KeyRoute(KeyRouteKind.Refused, Notice: listNotice));
                }
                else
                {
                    await Assert.That(own is null ? route.Kind == KeyRouteKind.None : route.Kind == KeyRouteKind.Action).IsTrue();
                }
            }
        }
    }

    [Test]
    public async Task No_kind_maps_a_key_the_router_keeps()
    {
        foreach (var kind in MyWorkKeyboard.Kinds.Append(DeploymentsKeyboard.Kind).Append(ReleasesKeyboard.Kind).Append(PipelineKeyboard.PipelineKind))
        {
            foreach (var (key, modifiers) in _routerKeys)
            {
                await Assert.That(kind.ActionFor(key, modifiers)).IsNull();
            }
        }
    }

    [Test]
    public async Task Q_in_the_list_re_queues_nothing_on_any_page_that_shows_pull_requests_and_says_where_to_go()
    {
        // The Pull requests page, the Merge queue page and home all use the pull request kind; the side pane too.
        var kind = PullRequestKeyboard.Kind;
        var map = Home(kind, null, false);

        var inList = PaneKeys.Route(Pane.List, Key.Q, KeyModifiers.None, map);
        var inDetail = PaneKeys.Route(Pane.Detail, Key.Q, KeyModifiers.None, map);
        var beside = PaneKeys.Route(Pane.Side, Key.Q, KeyModifiers.None, Home(WorkItemKeyboard.Kind, kind, false));

        await Assert.That(inList.Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(inList.Notice).StartsWith("Q re-queues the check under the detail pane's cursor");
        await Assert.That(inDetail).IsEqualTo(new KeyRoute(KeyRouteKind.Action, Name: PullRequestActions.RequeueCheck.Name));
        await Assert.That(beside).IsEqualTo(new KeyRoute(KeyRouteKind.Action, Name: PullRequestActions.RequeueCheck.Name));
        await Assert.That(MyWorkKeyboard.Kinds).Contains(kind);
    }

    [Test]
    [Arguments(Key.J, KeyModifiers.None, KeyRouteKind.MoveSelection, KeyRouteKind.MoveLink, 1)]
    [Arguments(Key.Down, KeyModifiers.None, KeyRouteKind.MoveSelection, KeyRouteKind.MoveLink, 1)]
    [Arguments(Key.K, KeyModifiers.None, KeyRouteKind.MoveSelection, KeyRouteKind.MoveLink, -1)]
    [Arguments(Key.Up, KeyModifiers.None, KeyRouteKind.MoveSelection, KeyRouteKind.MoveLink, -1)]
    [Arguments(Key.Enter, KeyModifiers.None, KeyRouteKind.FocusPane, KeyRouteKind.OpenLink, 0)]
    [Arguments(Key.Enter, KeyModifiers.Shift, KeyRouteKind.None, KeyRouteKind.OpenLink, 0)]
    [Arguments(Key.Escape, KeyModifiers.None, KeyRouteKind.None, KeyRouteKind.FocusPane, 0)]
    [Arguments(Key.H, KeyModifiers.None, KeyRouteKind.None, KeyRouteKind.FocusPane, 0)]
    [Arguments(Key.L, KeyModifiers.None, KeyRouteKind.FocusPane, KeyRouteKind.None, 0)]
    [Arguments(Key.F6, KeyModifiers.None, KeyRouteKind.FocusPane, KeyRouteKind.FocusPane, 0)]
    [Arguments(Key.F6, KeyModifiers.Shift, KeyRouteKind.FocusPane, KeyRouteKind.FocusPane, 0)]
    [Arguments(Key.C, KeyModifiers.Control, KeyRouteKind.Copy, KeyRouteKind.Copy, 0)]
    [Arguments(Key.O, KeyModifiers.None, KeyRouteKind.Action, KeyRouteKind.Action, 0)]
    [Arguments(Key.A, KeyModifiers.None, KeyRouteKind.Action, KeyRouteKind.Action, 0)]
    [Arguments(Key.D2, KeyModifiers.None, KeyRouteKind.Action, KeyRouteKind.Action, 0)]
    [Arguments(Key.J, KeyModifiers.Shift, KeyRouteKind.Action, KeyRouteKind.Action, 0)]
    public async Task Each_key_means_what_the_focused_pane_makes_of_it(Key key, KeyModifiers modifiers, KeyRouteKind inList, KeyRouteKind inDetail, int delta)
    {
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]);

        var list = PaneKeys.Route(Pane.List, key, modifiers, map);
        var detail = PaneKeys.Route(Pane.Detail, key, modifiers, map);

        await Assert.That(list.Kind).IsEqualTo(inList);
        await Assert.That(detail.Kind).IsEqualTo(inDetail);
        await Assert.That(list.Delta).IsEqualTo(inList == KeyRouteKind.MoveSelection ? delta : 0);
        await Assert.That(detail.Delta).IsEqualTo(inDetail == KeyRouteKind.MoveLink ? delta : 0);

        // The arrows go by lines, where a line of the list holds several rows; j and k walk every row.
        await Assert.That(list.Name == PaneKeys.LineName).IsEqualTo(key is Key.Up or Key.Down);

        // The list and the detail pane share one subject: an action key starts the same action in both.
        if (list.Kind is KeyRouteKind.Action or KeyRouteKind.Copy)
        {
            await Assert.That(list.Name).IsEqualTo(detail.Name);
        }

        // Esc in the detail pane first asks its links to go back (an open diff closes); Shift+Enter opens in the browser.
        if ((key, modifiers) == (Key.Escape, KeyModifiers.None))
        {
            await Assert.That(detail.Name).IsEqualTo(PaneKeys.BackName);
        }
        else if ((key, modifiers) == (Key.Enter, KeyModifiers.Shift))
        {
            await Assert.That(detail.Name).IsEqualTo(PaneKeys.BrowserName);
        }
        if (list.Kind == KeyRouteKind.FocusPane)
        {
            await Assert.That(list.Pane).IsEqualTo(Pane.Detail);
        }

        if (detail.Kind == KeyRouteKind.FocusPane)
        {
            await Assert.That(detail.Pane).IsEqualTo(Pane.List);
        }
    }

    [Test]
    public async Task Without_a_selection_the_list_keeps_the_focus_and_no_action_key_acts()
    {
        var map = new PaneKeyMap(null, null, MyWorkKeyboard.Kinds);

        await Assert.That(PaneKeys.Route(Pane.List, Key.Enter, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.None);
        await Assert.That(PaneKeys.Route(Pane.List, Key.L, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.None);
        await Assert.That(PaneKeys.Route(Pane.List, Key.F6, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.None);
        await Assert.That(PaneKeys.Route(Pane.List, Key.A, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.None);
        await Assert.That(PaneKeys.Route(Pane.List, Key.C, KeyModifiers.Control, map).Kind).IsEqualTo(KeyRouteKind.None);
        await Assert.That(PaneKeys.Route(Pane.List, Key.J, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.MoveSelection);
    }

    [Test]
    public async Task Alt_alone_with_a_number_chooses_a_project_the_page_has()
    {
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, MyWorkKeyboard.Kinds) { ProjectChoices = 3 };
        Key[] digits = [Key.D1, Key.D2, Key.D3, Key.D4, Key.D5];
        for (var i = 0; i < digits.Length; i++)
        {
            foreach (var pane in new[] { Pane.List, Pane.Detail })
            {
                var route = PaneKeys.Route(pane, digits[i], KeyModifiers.Alt, map);
                await Assert.That((route.Kind, route.Delta)).IsEqualTo(i < 3 ? (KeyRouteKind.ChooseProject, i + 1) : (KeyRouteKind.None, 0));
            }

            // Ctrl+Alt is AltGr, which types a character on many keyboards.
            foreach (var other in new[] { KeyModifiers.Control | KeyModifiers.Alt, KeyModifiers.Alt | KeyModifiers.Shift, KeyModifiers.Alt | KeyModifiers.Meta, KeyModifiers.None })
            {
                await Assert.That(PaneKeys.ProjectFor(digits[i], other)).IsEqualTo(0);
            }
        }

        // Alt with the keypad types a character by its number.
        await Assert.That(PaneKeys.ProjectFor(Key.NumPad1, KeyModifiers.Alt)).IsEqualTo(0);

        // Not under a full-page diff, which says so.
        var covered = PaneKeys.Route(Pane.Detail, Key.D2, KeyModifiers.Alt, map with { IsExpanded = true });
        await Assert.That((covered.Kind, covered.Notice)).IsEqualTo((KeyRouteKind.Refused, "Alt+2 chooses the page's project, and a diff has the full page: Z leaves it."));
        await Assert.That(PaneKeys.Route(Pane.List, Key.D1, KeyModifiers.Alt, map with { ProjectChoices = 0 }).Kind).IsEqualTo(KeyRouteKind.None);
    }

    [Test]
    public async Task A_key_of_another_kind_is_refused_with_a_notice_that_names_the_subject()
    {
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, MyWorkKeyboard.Kinds);

        var route = PaneKeys.Route(Pane.Detail, Key.T, KeyModifiers.None, map);

        await Assert.That(route.Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(route.Notice).IsEqualTo("T does nothing on !4821: it is a work item key. Keys act on the selection only.");
        await Assert.That(PaneKeys.Route(Pane.List, Key.X, KeyModifiers.Shift, map).Notice).Contains("Shift+X does nothing on !4821: it is a pipeline run key");
    }

    [Test]
    public async Task On_the_deployments_page_a_target_takes_O_and_refuses_the_approvals_keys()
    {
        var map = new PaneKeyMap("orders-api · Prod", DeploymentsKeyboard.Kind, DeploymentsKeyboard.Kinds);

        await Assert.That(PaneKeys.Route(Pane.List, Key.O, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.Action);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.A, KeyModifiers.None, map).Notice)
            .IsEqualTo("A does nothing on orders-api · Prod: it is a deploy approval key. Keys act on the selection only.");
        await Assert.That(PaneKeys.Route(Pane.List, Key.T, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.None);
    }

    [Test]
    public async Task On_the_releases_page_o_opens_the_version_from_both_panes_and_the_side_pane_s_tab_keeps_its_own_keys()
    {
        var map = new PaneKeyMap("v2.8.0", ReleasesKeyboard.Kind, [ReleasesKeyboard.Kind])
        {
            Side = new SideKeyMap("Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds),
        };

        foreach (var pane in new[] { Pane.List, Pane.Detail })
        {
            var open = PaneKeys.Route(pane, Key.O, KeyModifiers.None, map);
            await Assert.That(open.Kind).IsEqualTo(KeyRouteKind.Action);
            await Assert.That(open.Name).IsEqualTo(ReleaseActions.Open.Name);

            // A key no kind on the page maps goes on to the window, as before.
            await Assert.That(PaneKeys.Route(pane, Key.T, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.None);
        }

        // In the side pane the work item tab's keys act on it, and a version's own key is the tab's there.
        var next = PaneKeys.Route(Pane.Side, Key.T, KeyModifiers.None, map);
        await Assert.That(next.Kind).IsEqualTo(KeyRouteKind.Action);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.O, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.Action);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.A, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.Refused);
    }

    [Test]
    public async Task Apply_moves_the_focus_and_says_so_to_the_view()
    {
        var page = new FakePage();
        var moved = new List<Pane>();
        page.Panes.FocusMoved += (_, pane) => moved.Add(pane);
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]);

        foreach (var (key, modifiers) in new[] { (Key.Enter, KeyModifiers.None), (Key.Escape, KeyModifiers.None), (Key.L, KeyModifiers.None), (Key.H, KeyModifiers.None), (Key.F6, KeyModifiers.None), (Key.F6, KeyModifiers.Shift) })
        {
            await Assert.That(PaneKeys.Apply(PaneKeys.Route(page.Panes.Focused, key, modifiers, map), page, out _)).IsTrue();
        }

        await Assert.That(moved).IsEquivalentTo([Pane.Detail, Pane.List, Pane.Detail, Pane.List, Pane.Detail, Pane.List], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.List);
    }

    [Test]
    public async Task Apply_moves_the_selection_in_the_list_and_the_link_cursor_in_the_detail_pane()
    {
        var page = new FakePage();
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]);

        await Assert.That(PaneKeys.Apply(PaneKeys.Route(Pane.List, Key.J, KeyModifiers.None, map), page, out var row)).IsTrue();
        await Assert.That(row).IsEqualTo("row 1");
        await Assert.That(page.Cursor.Current).IsNull();

        page.Panes.Focus(Pane.Detail);
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.J, KeyModifiers.None, map), page, out row);
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Down, KeyModifiers.None, map), page, out _);
        await Assert.That(row).IsNull();
        await Assert.That(page.Moves).IsEqualTo(1);
        await Assert.That(page.Cursor.Current!.Value).IsEqualTo("b");
        await Assert.That(page.Cursor.Items[1].IsCursor).IsTrue();
        await Assert.That(page.Cursor.Items[0].IsCursor).IsFalse();

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Enter, KeyModifiers.None, map), page, out _);
        await Assert.That(page.Opened).IsEquivalentTo(["b"]);
        await Assert.That(page.Panes.Notice).IsNull();
    }

    [Test]
    public async Task Apply_says_why_when_a_key_does_nothing_and_the_next_key_clears_it()
    {
        var page = new FakePage();
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, MyWorkKeyboard.Kinds);
        page.Cursor.Reset(["a", "b"]);
        page.Panes.Focus(Pane.Detail);

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.T, KeyModifiers.None, map), page, out _);
        await Assert.That(page.Panes.Notice).StartsWith("T does nothing on !4821");
        await Assert.That(page.Started).IsEmpty();

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Enter, KeyModifiers.None, map), page, out _);
        await Assert.That(page.Panes.Notice).StartsWith("No link is under the cursor");
        await Assert.That(page.Opened).IsEmpty();

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.A, KeyModifiers.None, map), page, out _);
        await Assert.That(page.Panes.Notice).IsNull();
        await Assert.That(page.Started).IsEquivalentTo([PullRequestActions.Approve.Name]);

        page.LinksShown = false;
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.K, KeyModifiers.None, map), page, out _);
        await Assert.That(page.Panes.Notice).Contains("has no links here");

        // Not the router's key: the notice stays (the key went elsewhere).
        await Assert.That(PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Y, KeyModifiers.None, map), page, out _)).IsFalse();
        await Assert.That(page.Panes.Notice).IsNotNull();
        page.Panes.Focus(Pane.List);
        await Assert.That(page.Panes.Notice).IsNull();
    }

    [Test]
    public async Task Copy_goes_to_the_focused_subject_from_any_pane()
    {
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind])
        {
            Side = new SideKeyMap("Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds),
        };
        foreach (var pane in Enum.GetValues<Pane>())
        {
            await Assert.That(PaneKeys.Route(pane, Key.C, KeyModifiers.Control, map).Name).IsEqualTo(CopyActions.IdName);
            await Assert.That(PaneKeys.Route(pane, Key.C, KeyModifiers.Control | KeyModifiers.Shift, map).Name).IsEqualTo(CopyActions.LinkName);
        }
    }

    [Test]
    public async Task Follow_does_not_ask_the_view_to_move_the_keyboard_focus_and_reset_goes_back_to_the_list()
    {
        var panes = new PaneFocus();
        var moved = 0;
        panes.FocusMoved += (_, _) => moved++;

        panes.Follow(Pane.Detail);
        await Assert.That(panes.IsDetailFocused).IsTrue();
        await Assert.That(panes.PaneName).IsEqualTo("Detail");
        panes.Notice = "x";
        panes.Reset();

        await Assert.That(moved).IsEqualTo(0);
        await Assert.That(panes.IsListFocused).IsTrue();
        await Assert.That(panes.HasNotice).IsFalse();
    }

    [Test]
    public async Task Key_text_names_keys_as_the_hints_do()
    {
        await Assert.That(PaneKeys.KeyText(Key.D2, KeyModifiers.None)).IsEqualTo("2");
        await Assert.That(PaneKeys.KeyText(Key.NumPad4, KeyModifiers.None)).IsEqualTo("4");
        await Assert.That(PaneKeys.KeyText(Key.X, KeyModifiers.Shift)).IsEqualTo("Shift+X");
        await Assert.That(PaneKeys.KeyText(Key.C, KeyModifiers.Control | KeyModifiers.Shift)).IsEqualTo("Ctrl+Shift+C");
    }

    [Test]
    public async Task With_a_side_pane_l_h_esc_and_f6_move_across_three_panes()
    {
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, MyWorkKeyboard.Kinds)
        {
            Side = new SideKeyMap("Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds),
        };

        await Assert.That(PaneKeys.Route(Pane.List, Key.L, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.L, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.L, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.None);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.H, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.Escape, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.Escape, KeyModifiers.None, map with { Side = map.Side! with { ReturnTo = Pane.List } }).Pane).IsEqualTo(Pane.List);

        // F6 goes round list, detail, side; Shift+F6 the other way.
        await Assert.That(PaneKeys.Route(Pane.List, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.List);
        await Assert.That(PaneKeys.Route(Pane.List, Key.F6, KeyModifiers.Shift, map).Pane).IsEqualTo(Pane.Side);

        // Nothing selected: the detail pane is skipped and h goes to the list.
        var empty = map with { Subject = null, Kind = null };
        await Assert.That(PaneKeys.Route(Pane.List, Key.L, KeyModifiers.None, empty).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.List, Key.F6, KeyModifiers.None, empty).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.H, KeyModifiers.None, empty).Pane).IsEqualTo(Pane.List);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.Escape, KeyModifiers.None, empty).Pane).IsEqualTo(Pane.List);
    }

    [Test]
    [Arguments(Key.Tab, KeyModifiers.Control, 1)]
    [Arguments(Key.PageDown, KeyModifiers.Control, 1)]
    [Arguments(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift, -1)]
    [Arguments(Key.PageUp, KeyModifiers.Control, -1)]
    public async Task The_tab_keys_move_between_the_side_pane_s_tabs_from_any_pane(Key key, KeyModifiers modifiers, int delta)
    {
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind])
        {
            Side = new SideKeyMap("Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds),
        };

        foreach (var pane in Enum.GetValues<Pane>())
        {
            var route = PaneKeys.Route(pane, key, modifiers, map);
            await Assert.That(route.Kind).IsEqualTo(KeyRouteKind.MoveTab);
            await Assert.That(route.Delta).IsEqualTo(delta);
        }

        // No side pane: the key is not the router's.
        await Assert.That(PaneKeys.Route(Pane.List, key, modifiers, map with { Side = null }).Kind).IsEqualTo(KeyRouteKind.None);
    }

    [Test]
    public async Task In_the_side_pane_keys_act_on_its_tab_and_another_kind_s_key_is_refused_there()
    {
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, MyWorkKeyboard.Kinds)
        {
            Side = new SideKeyMap("Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds),
        };

        await Assert.That(PaneKeys.Route(Pane.Side, Key.T, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.Action);
        var refused = PaneKeys.Route(Pane.Side, Key.A, KeyModifiers.None, map);
        await Assert.That(refused.Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(refused.Notice).StartsWith("A does nothing on Task 4150: it is a ");
        await Assert.That(refused.Notice).EndsWith(" key. Keys act on the side pane's tab only; Esc goes back.");
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.A, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.Action);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.J, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.MoveLink);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.Enter, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.OpenLink);
        await Assert.That(PaneKeys.Route(Pane.List, Key.W, KeyModifiers.Control, map).Notice).IsEqualTo("Ctrl+W closes the side pane's tab (Task 4150): l or F6 goes there first.");

        // The side pane lost its last tab under the key: nothing acts, nothing falls through.
        await Assert.That(PaneKeys.Route(Pane.Side, Key.T, KeyModifiers.None, map with { Side = null }).Kind).IsEqualTo(KeyRouteKind.None);
    }

    [Test]
    public async Task In_a_narrow_window_the_tab_keys_and_the_pane_keys_are_the_wide_ones_and_ctrl_w_spares_the_selection()
    {
        var wide = Home(PullRequestKeyboard.Kind, WorkItemKeyboard.Kind);
        var narrow = Home(PullRequestKeyboard.Kind, WorkItemKeyboard.Kind, stage: true);

        // h, l, Esc, F6, Enter and the tab keys route as in a wide window: what differs is what the stage then shows.
        foreach (var pane in Enum.GetValues<Pane>())
        {
            foreach (var (key, modifiers) in _routerKeys.Where(k => k != (Key.W, KeyModifiers.Control)))
            {
                await Assert.That(PaneKeys.Route(pane, key, modifiers, narrow)).IsEqualTo(PaneKeys.Route(pane, key, modifiers, wide));
            }
        }

        await Assert.That(PaneKeys.Route(Pane.Side, Key.W, KeyModifiers.Control, narrow).Kind).IsEqualTo(KeyRouteKind.CloseTab);
        var refused = PaneKeys.Route(Pane.Detail, Key.W, KeyModifiers.Control, narrow);
        await Assert.That(refused.Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(refused.Notice).IsEqualTo("Ctrl+W does nothing on the selection's tab (Subject 1): it shows the list's selection and stays. Ctrl+Tab or l goes to Side 1.");
        var none = PaneKeys.Route(Pane.List, Key.W, KeyModifiers.Control, narrow with { Subject = null, Kind = null });
        await Assert.That(none.Notice).StartsWith("Ctrl+W does nothing on the selection's tab (nothing selected)");
    }

    [Test]
    public async Task Apply_moves_the_side_pane_s_tab_focuses_it_and_closes_it()
    {
        var page = new FakePage();
        var side = new FakeSide();
        page.Panes.Side = side;
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]) { Side = side.Keys };

        PaneKeys.Apply(PaneKeys.Route(Pane.List, Key.Tab, KeyModifiers.Control, map), page, out _);
        await Assert.That(side.Moves).IsEquivalentTo([1]);
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(page.Panes.SideReturn).IsEqualTo(Pane.List);

        PaneKeys.Apply(PaneKeys.Route(Pane.Side, Key.W, KeyModifiers.Control, map), page, out _);
        await Assert.That(side.Closed).IsEqualTo(1);
    }

    [Test]
    public async Task Going_into_the_side_pane_remembers_where_from()
    {
        var panes = new PaneFocus();
        panes.Focus(Pane.Detail);
        panes.Follow(Pane.Side);
        await Assert.That(panes.SideReturn).IsEqualTo(Pane.Detail);
        await Assert.That(panes.PaneName).IsEqualTo("Side");

        // Moving within the side pane keeps it; a page change goes back to the list.
        panes.Focus(Pane.Side);
        await Assert.That(panes.SideReturn).IsEqualTo(Pane.Detail);
        panes.Reset();
        await Assert.That(panes.IsListFocused).IsTrue();
    }

    private static PaneKeyMap Hidden(bool selected, bool hasSide, bool listHidden, bool sideHidden, Pane returnTo = Pane.Detail) =>
        new(selected ? "!4821" : null, selected ? PullRequestKeyboard.Kind : null, MyWorkKeyboard.Kinds)
        {
            Side = hasSide ? new SideKeyMap("Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds) { ReturnTo = returnTo } : null,
            ListHidden = listHidden,
            SideHidden = sideHidden,
        };

    public static IEnumerable<Func<(Pane Pane, bool Selected, bool HasSide, bool ListHidden, bool SideHidden)>> HiddenStates() =>
        from pane in Enum.GetValues<Pane>()
        from selected in _withAndWithoutSide
        from hasSide in _withAndWithoutSide
        from listHidden in _withAndWithoutSide
        from sideHidden in _withAndWithoutSide
        where (hasSide || !sideHidden) && !(pane == Pane.List && listHidden) && !(pane == Pane.Side && (!hasSide || sideHidden))
        select (Func<(Pane, bool, bool, bool, bool)>)(() => (pane, selected, hasSide, listHidden, sideHidden));

    [Test]
    [MethodDataSource(nameof(HiddenStates))]
    public async Task Ctrl_b_and_ctrl_alt_b_hide_and_show_from_every_pane_and_never_leave_the_focus_on_a_hidden_pane(
        Pane pane, bool selected, bool hasSide, bool listHidden, bool sideHidden)
    {
        var map = Hidden(selected, hasSide, listHidden, sideHidden);

        var list = PaneKeys.Route(pane, Key.B, KeyModifiers.Control, map);
        await Assert.That(list.Kind).IsEqualTo(KeyRouteKind.ToggleList);
        if (listHidden)
        {
            // Showing it moves nothing.
            await Assert.That(list.Pane).IsEqualTo(pane);
        }
        else
        {
            await Assert.That(list.Pane).IsNotEqualTo(Pane.List);
            await Assert.That(list.Pane == Pane.Side && (!hasSide || sideHidden)).IsFalse();
            await Assert.That(pane == Pane.List ? list.Pane : pane).IsEqualTo(list.Pane);
        }

        var side = PaneKeys.Route(pane, Key.B, KeyModifiers.Control | KeyModifiers.Alt, map);
        if (!hasSide)
        {
            await Assert.That(side.Kind).IsEqualTo(KeyRouteKind.Refused);
            await Assert.That(side.Notice).IsEqualTo("Ctrl+Alt+B hides or shows the side pane: nothing is open beside.");
            return;
        }

        await Assert.That(side.Kind).IsEqualTo(KeyRouteKind.ToggleSide);
        if (sideHidden)
        {
            await Assert.That(side.Pane).IsEqualTo(pane);
        }
        else
        {
            await Assert.That(side.Pane).IsNotEqualTo(Pane.Side);
            await Assert.That(side.Pane == Pane.List && listHidden).IsFalse();
            await Assert.That(pane == Pane.Side ? side.Pane : pane).IsEqualTo(side.Pane);
        }
    }

    [Test]
    [MethodDataSource(nameof(HiddenStates))]
    public async Task No_key_moves_the_focus_onto_a_hidden_pane(Pane pane, bool selected, bool hasSide, bool listHidden, bool sideHidden)
    {
        var map = Hidden(selected, hasSide, listHidden, sideHidden);
        foreach (var (key, modifiers) in _routerKeys)
        {
            var route = PaneKeys.Route(pane, key, modifiers, map);
            if (route.Kind == KeyRouteKind.FocusPane)
            {
                await Assert.That(route.Pane == Pane.List && listHidden).IsFalse();
                await Assert.That(route.Pane == Pane.Side && sideHidden).IsFalse();
            }
        }
    }

    [Test]
    public async Task Hiding_the_focused_pane_moves_the_focus_where_the_table_says()
    {
        // The list: to the detail pane, or with nothing selected to the side pane when one shows.
        await Assert.That(PaneKeys.Route(Pane.List, Key.B, KeyModifiers.Control, Hidden(true, true, false, false)).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.List, Key.B, KeyModifiers.Control, Hidden(false, true, false, false)).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.List, Key.B, KeyModifiers.Control, Hidden(false, true, false, true)).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.List, Key.B, KeyModifiers.Control, Hidden(false, false, false, false)).Pane).IsEqualTo(Pane.Detail);

        // The side pane: back where it came from, never into a hidden list.
        await Assert.That(PaneKeys.Route(Pane.Side, Key.B, KeyModifiers.Control | KeyModifiers.Alt, Hidden(true, true, false, false)).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.B, KeyModifiers.Control | KeyModifiers.Alt, Hidden(true, true, false, false, Pane.List)).Pane).IsEqualTo(Pane.List);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.B, KeyModifiers.Control | KeyModifiers.Alt, Hidden(false, true, false, false)).Pane).IsEqualTo(Pane.List);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.B, KeyModifiers.Control | KeyModifiers.Alt, Hidden(true, true, true, false, Pane.List)).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.B, KeyModifiers.Control | KeyModifiers.Alt, Hidden(false, true, true, false)).Pane).IsEqualTo(Pane.Detail);
    }

    [Test]
    public async Task With_the_list_hidden_h_and_esc_stay_with_a_notice_that_names_ctrl_b_and_f6_skips_the_list()
    {
        var map = Hidden(true, true, listHidden: true, sideHidden: false);

        var esc = PaneKeys.Route(Pane.Detail, Key.Escape, KeyModifiers.None, map);
        await Assert.That(esc.Kind).IsEqualTo(KeyRouteKind.FocusPane);
        await Assert.That(esc.Pane).IsEqualTo(Pane.Detail);
        await Assert.That(esc.Name).IsEqualTo(PaneKeys.BackName);
        await Assert.That(esc.Notice).IsEqualTo("Esc does nothing here: the list is hidden. Ctrl+B shows it.");

        var h = PaneKeys.Route(Pane.Detail, Key.H, KeyModifiers.None, map);
        await Assert.That(h.Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(h.Notice).IsEqualTo("h does nothing here: the list is hidden. Ctrl+B shows it.");

        // From the side pane h and Esc go to the detail pane, even with nothing selected.
        var empty = Hidden(false, true, listHidden: true, sideHidden: false, returnTo: Pane.List);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.H, KeyModifiers.None, empty).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.Escape, KeyModifiers.None, empty).Pane).IsEqualTo(Pane.Detail);

        // F6 goes round the detail pane and the side pane only.
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.F6, KeyModifiers.Shift, map).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.F6, KeyModifiers.None, empty).Pane).IsEqualTo(Pane.Detail);
    }

    [Test]
    public async Task With_the_side_pane_hidden_l_and_ctrl_w_say_how_to_show_it_and_f6_skips_it()
    {
        var map = Hidden(true, true, listHidden: false, sideHidden: true);

        var l = PaneKeys.Route(Pane.Detail, Key.L, KeyModifiers.None, map);
        await Assert.That(l.Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(l.Notice).IsEqualTo("The side pane is hidden (Task 4150 stays open in it): Ctrl+Alt+B shows it.");
        await Assert.That(PaneKeys.Route(Pane.List, Key.L, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);

        var w = PaneKeys.Route(Pane.List, Key.W, KeyModifiers.Control, map);
        await Assert.That(w.Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(w.Notice).IsEqualTo("Ctrl+W closes the side pane's tab (Task 4150), and the side pane is hidden: Ctrl+Alt+B shows it.");

        await Assert.That(PaneKeys.Route(Pane.List, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.List);

        // Ctrl+Tab is still the side pane's: Apply shows it again (below).
        await Assert.That(PaneKeys.Route(Pane.List, Key.Tab, KeyModifiers.Control, map).Kind).IsEqualTo(KeyRouteKind.MoveTab);
    }

    [Test]
    public async Task Apply_hides_and_shows_and_moves_the_focus_off_the_hidden_pane()
    {
        var page = new FakePage();
        var side = new FakeSide();
        page.Panes.Side = side;
        PaneKeyMap Map() => new("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind])
        {
            Side = side.Keys,
            ListHidden = page.Panes.IsListHidden,
            SideHidden = page.Panes.IsSideHidden,
        };

        PaneKeys.Apply(PaneKeys.Route(page.Panes.Focused, Key.B, KeyModifiers.Control, Map()), page, out _);
        await Assert.That(page.Panes.IsListHidden).IsTrue();
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.Detail);
        await Assert.That(page.Panes.ListToggleText).IsEqualTo("show list");

        // Esc stays and says why; the notice is set, the focus does not move.
        PaneKeys.Apply(PaneKeys.Route(page.Panes.Focused, Key.Escape, KeyModifiers.None, Map()), page, out _);
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.Detail);
        await Assert.That(page.Panes.Notice).Contains("Ctrl+B shows it");

        page.Panes.Focus(Pane.Side);
        PaneKeys.Apply(PaneKeys.Route(page.Panes.Focused, Key.B, KeyModifiers.Control | KeyModifiers.Alt, Map()), page, out _);
        await Assert.That(page.Panes.IsSideHidden).IsTrue();
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.Detail);
        await Assert.That(page.Panes.SideToggleText).IsEqualTo("show side");

        // Ctrl+Tab shows the side pane again on the tab it showed, and focuses it.
        PaneKeys.Apply(PaneKeys.Route(page.Panes.Focused, Key.Tab, KeyModifiers.Control, Map()), page, out _);
        await Assert.That(page.Panes.IsSideHidden).IsFalse();
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(side.Moves).IsEmpty();

        // Showing the list moves nothing.
        PaneKeys.Apply(PaneKeys.Route(page.Panes.Focused, Key.B, KeyModifiers.Control, Map()), page, out _);
        await Assert.That(page.Panes.IsListHidden).IsFalse();
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.Side);
    }

    [Test]
    public async Task Pane_focus_never_rests_on_a_hidden_pane()
    {
        var panes = new PaneFocus();
        panes.SetListHidden(true, Pane.Detail);
        panes.Focus(Pane.List);
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);
        panes.Follow(Pane.List);
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);
        panes.Reset();
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);

        // Kept across pages (Reset does not show it); showing it moves nothing.
        await Assert.That(panes.IsListHidden).IsTrue();
        panes.SetListHidden(false, Pane.List);
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);
        panes.Reset();
        await Assert.That(panes.Focused).IsEqualTo(Pane.List);

        panes.SetSideHidden(true, Pane.List);
        panes.Focus(Pane.Side);
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);
    }

    [Test]
    public async Task No_kind_maps_Shift_Z()
    {
        KeyKind[] kinds = [.. MyWorkKeyboard.Kinds, DeploymentsKeyboard.Kind, ReleasesKeyboard.Kind];
        foreach (var kind in kinds)
        {
            await Assert.That(kind.ActionFor(Key.Z, KeyModifiers.Shift)).IsNull();
        }
    }

    // !4821 in the main area over the Sprints page, beside it a tab: Task 4150, or the page's selection (Story 4101).
    private static PaneKeyMap Moved(bool selectionBeside, bool sideHidden = false) => new("!4821", PullRequestKeyboard.Kind, MyWorkKeyboard.Kinds)
    {
        Side = new SideKeyMap(selectionBeside ? "Story 4101" : "Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds) { IsSelection = selectionBeside },
        SideHidden = sideHidden,
        BackTo = "Sprints",
    };

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task With_an_item_in_the_main_area_it_is_the_detail_pane_and_no_key_reaches_the_list(bool selectionBeside)
    {
        var map = Moved(selectionBeside);
        foreach (var pane in new[] { Pane.Detail, Pane.Side })
        {
            foreach (var (key, modifiers) in _routerKeys)
            {
                var route = PaneKeys.Route(pane, key, modifiers, map);
                await Assert.That(route.Kind == KeyRouteKind.FocusPane && route.Pane == Pane.List).IsFalse();
                await Assert.That(route.Kind).IsNotEqualTo(KeyRouteKind.MoveSelection);
                await Assert.That(route.Kind).IsNotEqualTo(KeyRouteKind.ToggleList);
            }
        }

        await Assert.That(PaneKeys.Route(Pane.Detail, Key.A, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.Action);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.L, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.H, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Side);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.F6, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.J, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.MoveLink);
    }

    [Test]
    public async Task With_an_item_in_the_main_area_Esc_and_Shift_Z_go_back_Ctrl_W_closes_it_and_Ctrl_B_says_why_not()
    {
        var map = Moved(selectionBeside: true);

        await Assert.That(PaneKeys.Route(Pane.Detail, Key.Escape, KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.BackFromMain);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.Escape, KeyModifiers.None, map).Pane).IsEqualTo(Pane.Detail);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.Z, KeyModifiers.Shift, map).Kind).IsEqualTo(KeyRouteKind.ToggleMain);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.Z, KeyModifiers.Shift, map).Kind).IsEqualTo(KeyRouteKind.ToggleMain);
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.W, KeyModifiers.Control, map).Kind).IsEqualTo(KeyRouteKind.CloseTab);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.W, KeyModifiers.Control, Moved(selectionBeside: false)).Kind).IsEqualTo(KeyRouteKind.CloseTab);

        // The page's selection has no close.
        var selection = PaneKeys.Route(Pane.Side, Key.W, KeyModifiers.Control, map);
        await Assert.That(selection.Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(selection.Notice).IsEqualTo("Ctrl+W does nothing on the selection's tab (Story 4101): it shows the list's selection and stays.");

        foreach (var pane in new[] { Pane.Detail, Pane.Side })
        {
            var list = PaneKeys.Route(pane, Key.B, KeyModifiers.Control, map);
            await Assert.That(list.Kind).IsEqualTo(KeyRouteKind.Refused);
            await Assert.That(list.Notice).IsEqualTo("Ctrl+B does nothing here: !4821 has the main area. Going back (Esc) shows Sprints with its list.");
        }

        await Assert.That(PaneKeys.Route(Pane.Detail, Key.H, KeyModifiers.None, map).Notice)
            .IsEqualTo("h does nothing here: !4821 has the main area and nothing is left of it. Esc goes back to Sprints.");
    }

    [Test]
    public async Task Shift_Z_without_a_tab_or_with_the_side_pane_hidden_says_why_nothing_moved()
    {
        await Assert.That(PaneKeys.Route(Pane.List, Key.Z, KeyModifiers.Shift, Hidden(true, false, false, false)).Notice)
            .IsEqualTo("Shift+Z moves the side pane's tab to the main area: nothing is open beside.");
        await Assert.That(PaneKeys.Route(Pane.List, Key.Z, KeyModifiers.Shift, Hidden(true, true, false, true)).Notice)
            .IsEqualTo("Shift+Z moves the side pane's tab (Task 4150) to the main area, and the side pane is hidden: Ctrl+Alt+B shows it.");
        await Assert.That(PaneKeys.Route(Pane.Detail, Key.Z, KeyModifiers.Shift, Moved(true, sideHidden: true)).Kind).IsEqualTo(KeyRouteKind.ToggleMain);
    }

    private sealed class FakeSide : ISidePane
    {
        public SideKeyMap? Keys { get; } = new("Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds);

        public PaneKeyMap KeyMap() => new(null, null, []) { Side = Keys };

        public List<int> Moves { get; } = [];

        public int Closed { get; private set; }

        public Pane? MoveTab(int delta)
        {
            Moves.Add(delta);
            return Pane.Side;
        }

        public bool CloseActive()
        {
            Closed++;
            return true;
        }
    }

    private sealed class FakePage : IPanePage
    {
        public FakePage() => Cursor = new LinkCursor(v =>
        {
            Opened.Add((string)v);
            return Task.CompletedTask;
        });

        public PaneFocus Panes { get; } = new();

        public string? SubjectName => "!4821";

        public LinkCursor Cursor { get; }

        public bool LinksShown { get; set; } = true;

        public IPaneLinks? Links => LinksShown ? Cursor : null;

        public List<string> Opened { get; } = [];

        public List<string> Started { get; } = [];

        public int Moves { get; private set; }

        public object? MoveSelection(int delta)
        {
            Moves++;
            if (Cursor.Count == 0)
            {
                Cursor.Reset(["a", "b", "c"]);
            }

            return "row " + Moves;
        }

        public bool StartAction(string name)
        {
            Started.Add(name);
            return true;
        }
    }
}
