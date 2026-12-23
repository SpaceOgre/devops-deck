using System.ComponentModel;
using Avalonia.Input;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Shared.Items;

/// <summary>
/// The side pane's tabs (<see cref="SidePaneViewModel"/>): one tab per item, at most eight with the one shown least
/// recently closed, closing one, the others or all, reading when shown, and where the focus goes.
/// </summary>
public class SidePaneViewModelTests
{
    [Test]
    public async Task Opening_an_item_adds_a_tab_shows_it_and_focuses_the_side_pane()
    {
        var (panes, side) = Create();
        var tab = new FakeTab("workitem", "4150");

        side.Open(tab, WorkItemKeyboard.Kind);

        await Assert.That(side.Tabs.Count).IsEqualTo(1);
        await Assert.That(side.ActiveTab).IsSameReferenceAs(tab);
        await Assert.That(tab.Shown).IsEqualTo(1);
        await Assert.That(panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(panes.SideSubject).IsEqualTo("workitem 4150");
        await Assert.That(side.Tabs[0].IsActive).IsTrue();
        await Assert.That(side.Tabs[0].IsPaneFocused).IsTrue();
    }

    [Test]
    public async Task One_item_is_one_tab_and_opening_it_again_shows_the_open_one()
    {
        var (_, side) = Create();
        var first = new FakeTab("workitem", "4150");
        side.Open(first, WorkItemKeyboard.Kind);
        side.Open(new FakeTab("pullrequest", "4760"), PullRequestKeyboard.Kind);
        var again = new FakeTab("workitem", "4150");

        var shown = side.Open(again, WorkItemKeyboard.Kind);

        await Assert.That(shown).IsSameReferenceAs(first);
        await Assert.That(side.Tabs.Count).IsEqualTo(2);
        await Assert.That(again.Disposed).IsTrue();
        await Assert.That(first.Disposed).IsFalse();
        await Assert.That(first.Shown).IsEqualTo(2);
    }

    [Test]
    public async Task A_new_tab_goes_after_the_active_one_while_the_side_pane_has_the_focus_else_at_the_end()
    {
        var (panes, side) = Create();
        side.Open(new FakeTab("workitem", "1"), null);
        side.Open(new FakeTab("workitem", "2"), null);
        side.Activate(side.Tabs[0]);

        side.Open(new FakeTab("workitem", "3"), null);
        await Assert.That(Ids(side)).IsEquivalentTo(["1", "3", "2"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        panes.Focus(Pane.List);
        side.Activate(side.Tabs[0]);
        side.Open(new FakeTab("workitem", "4"), null, focus: false);
        await Assert.That(Ids(side)).IsEquivalentTo(["1", "3", "2", "4"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(panes.Focused).IsEqualTo(Pane.List);
    }

    [Test]
    public async Task At_the_cap_the_tab_shown_least_recently_closes_with_a_notice()
    {
        var (panes, side) = Create();
        var tabs = Enumerable.Range(1, SidePaneViewModel.MaxTabs).Select(i => new FakeTab("workitem", i.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        foreach (var tab in tabs)
        {
            side.Open(tab, null);
        }

        // Tab 1 was opened first but shown again since: tab 2 is the one shown least recently.
        side.Activate(side.Tabs.Single(t => t.Tab == tabs[0]));
        side.Open(new FakeTab("workitem", "9"), null);

        await Assert.That(side.Tabs.Count).IsEqualTo(SidePaneViewModel.MaxTabs);
        await Assert.That(tabs[1].Disposed).IsTrue();
        await Assert.That(side.Tabs.Any(t => t.Tab == tabs[1])).IsFalse();
        await Assert.That(tabs[0].Disposed).IsFalse();
        await Assert.That(panes.Notice).IsEqualTo("Closed workitem 2: at most 8 tabs stay open beside, so the one shown least recently went.");
        await Assert.That(side.ActiveTab!.Ref.Id).IsEqualTo("9");
    }

    [Test]
    public async Task Closing_the_active_tab_shows_its_right_neighbour_else_its_left_and_disposes_it()
    {
        var (_, side) = Create();
        var a = new FakeTab("workitem", "a");
        var b = new FakeTab("workitem", "b");
        var c = new FakeTab("workitem", "c");
        side.Open(a, null);
        side.Open(b, null);
        side.Open(c, null);
        side.Activate(side.Tabs[1]);

        await Assert.That(side.CloseActive()).IsTrue();
        await Assert.That(b.Disposed).IsTrue();
        await Assert.That(side.ActiveTab).IsSameReferenceAs(c);

        side.CloseActive();
        await Assert.That(side.ActiveTab).IsSameReferenceAs(a);

        // Closing a tab that is not shown keeps the one shown.
        side.Open(b = new FakeTab("workitem", "b"), null);
        side.Close(side.Tabs[0]);
        await Assert.That(side.ActiveTab).IsSameReferenceAs(b);
        await Assert.That(a.Disposed).IsTrue();
    }

    [Test]
    public async Task Closing_the_last_tab_gives_the_focus_back_where_it_came_from()
    {
        var subject = "!4821";
        var (panes, side) = Create(() => subject);
        panes.Focus(Pane.Detail);
        side.Open(new FakeTab("workitem", "1"), null);
        await Assert.That(panes.SideReturn).IsEqualTo(Pane.Detail);

        side.CloseActive();
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);
        await Assert.That(side.HasTabs).IsFalse();
        await Assert.That(panes.SideSubject).IsNull();

        // From the detail pane, but nothing is selected any more: the list.
        side.Open(new FakeTab("workitem", "2"), null);
        subject = null;
        side.CloseAll();
        await Assert.That(panes.Focused).IsEqualTo(Pane.List);
    }

    [Test]
    public async Task Close_others_and_close_all()
    {
        var (_, side) = Create();
        var tabs = new[] { new FakeTab("workitem", "1"), new FakeTab("pullrequest", "2"), new FakeTab("pipelinerun", "3") };
        foreach (var tab in tabs)
        {
            side.Open(tab, null);
        }

        side.Tabs[1].CloseOthersCommand.Execute(null);
        await Assert.That(Ids(side)).IsEquivalentTo(["2"]);
        await Assert.That(side.ActiveTab).IsSameReferenceAs(tabs[1]);
        await Assert.That(tabs[0].Disposed && tabs[2].Disposed).IsTrue();

        side.Tabs[0].CloseAllCommand.Execute(null);
        await Assert.That(side.HasTabs).IsFalse();
        await Assert.That(side.ActiveTab).IsNull();
        await Assert.That(tabs[1].Disposed).IsTrue();
    }

    [Test]
    public async Task Moving_between_tabs_wraps_round_and_shows_each_tab_it_lands_on()
    {
        var (_, side) = Create();
        var a = new FakeTab("workitem", "a");
        var b = new FakeTab("workitem", "b");
        side.Open(a, null);
        side.Open(b, null);

        await Assert.That(side.MoveTab(1)).IsEqualTo(Pane.Side);
        await Assert.That(side.ActiveTab).IsSameReferenceAs(a);
        side.MoveTab(-1);
        await Assert.That(side.ActiveTab).IsSameReferenceAs(b);
        await Assert.That(a.Shown).IsEqualTo(2);
        await Assert.That(side.Tabs.Count(t => t.IsActive)).IsEqualTo(1);
    }

    [Test]
    public async Task Showing_the_page_again_tells_the_active_tab_so_it_reads_a_stale_item()
    {
        var (_, side) = Create();
        var a = new FakeTab("workitem", "a");
        var b = new FakeTab("workitem", "b");
        side.Open(a, null);
        side.Open(b, null);

        side.OnShown();

        await Assert.That(b.Shown).IsEqualTo(2);
        await Assert.That(a.Shown).IsEqualTo(1);
    }

    // A run beside follows its running job only while it is shown: another tab shown, or the side pane hidden, tells it.
    [Test]
    public async Task Another_tab_shown_or_the_side_pane_hidden_tells_the_tab_it_is_hidden()
    {
        var (_, side) = Create();
        var a = new FakeTab("workitem", "a");
        var b = new FakeTab("workitem", "b");
        side.Open(a, null);
        await Assert.That(a.Hidden).IsEqualTo(0);

        side.Open(b, null);
        await Assert.That(a.Hidden).IsEqualTo(1);
        await Assert.That(b.Hidden).IsEqualTo(0);

        side.OnHidden();
        await Assert.That(b.Hidden).IsEqualTo(1);
        await Assert.That(a.Hidden).IsEqualTo(1);
    }

    [Test]
    public async Task The_side_key_map_names_the_active_tab_its_kind_and_where_esc_goes()
    {
        var (panes, side) = Create(() => "!4821");
        await Assert.That(side.Keys).IsNull();
        panes.Focus(Pane.List);
        side.Open(new FakeTab("workitem", "4150"), WorkItemKeyboard.Kind);

        var map = side.KeyMap();

        await Assert.That(map.Subject).IsEqualTo("!4821");
        await Assert.That(map.Side!.Subject).IsEqualTo("workitem 4150");
        await Assert.That(map.Side.Kind).IsSameReferenceAs(WorkItemKeyboard.Kind);
        await Assert.That(map.Side.ReturnTo).IsEqualTo(Pane.List);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.T, KeyModifiers.None, map).Name).IsEqualTo(WorkItemKeyboard.Kind.ActionFor(Key.T, KeyModifiers.None));
    }

    [Test]
    public async Task Actions_and_links_go_to_the_active_tab()
    {
        var (_, side) = Create();
        var tab = new FakeTab("workitem", "4150");
        side.Open(tab, WorkItemKeyboard.Kind);

        await Assert.That(side.StartAction("next-state")).IsTrue();
        await Assert.That(tab.Started).IsEquivalentTo(["next-state"]);
        await Assert.That(side.Links).IsSameReferenceAs(tab.Links);
        await Assert.That(side.MoveSelection(1)).IsNull();
    }

    [Test]
    public async Task Disposing_the_pane_disposes_every_tab_and_lets_go_of_the_focus()
    {
        var (panes, side) = Create();
        var tab = new FakeTab("workitem", "1");
        side.Open(tab, null);

        side.Dispose();

        await Assert.That(tab.Disposed).IsTrue();
        await Assert.That(panes.Side).IsNull();
    }

    [Test]
    public async Task The_selection_s_tab_leads_the_strip_only_in_a_narrow_window_with_an_item_tab()
    {
        var (_, side, _) = CreateNarrow(new Row("!4821"));
        await Assert.That(side.StripTabs.Count).IsEqualTo(0);

        side.IsStage = true;
        await Assert.That(side.StripTabs.Count).IsEqualTo(0);

        side.Open(new FakeTab("workitem", "4150"), WorkItemKeyboard.Kind);
        await Assert.That(side.StripTabs.Count).IsEqualTo(2);
        await Assert.That(side.StripTabs[0]).IsSameReferenceAs(side.Selection);
        await Assert.That(side.StripTabs[1]).IsSameReferenceAs(side.Tabs[0]);

        side.IsStage = false;
        await Assert.That(side.StripTabs.Count).IsEqualTo(1);
        await Assert.That(side.StripTabs[0]).IsSameReferenceAs(side.Tabs[0]);

        side.IsStage = true;
        side.CloseAll();
        await Assert.That(side.StripTabs.Count).IsEqualTo(0);
    }

    [Test]
    public async Task The_selection_s_tab_follows_the_selection_and_its_data_and_cannot_be_closed()
    {
        var first = new Row("!4821");
        var (_, side, page) = CreateNarrow(first);
        side.IsStage = true;
        side.Open(new FakeTab("workitem", "4150"), WorkItemKeyboard.Kind);
        var raised = new List<string?>();
        side.Selection.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await Assert.That(side.Selection.Label).IsEqualTo("!4821");
        await Assert.That(side.Selection.DisplayTitle).IsEqualTo("Title of !4821");
        await Assert.That(side.Selection.CloseCommand).IsNull();
        await Assert.That(side.Selection.IsFocusable).IsFalse();
        await Assert.That(side.Selection.IsPinned).IsTrue();
        await Assert.That(side.Tabs[0].IsPinned).IsFalse();

        first.Title = "Renamed";
        await Assert.That(side.Selection.DisplayTitle).IsEqualTo("Renamed");
        await Assert.That(raised).Contains(nameof(StripTab.DisplayTitle));

        page.Subject = new Row("Task 4102", "4102");
        await Assert.That(side.Selection.Label).IsEqualTo("4102");
        await Assert.That(side.Selection.ToolTip).IsEqualTo("Task 4102 · Title of Task 4102 (the list's selection)");

        // The old row no longer moves the tab.
        raised.Clear();
        first.Title = "Again";
        await Assert.That(raised).IsEmpty();

        page.Subject = null;
        await Assert.That(side.Selection.Label).IsEqualTo("None");
        await Assert.That(side.Selection.DisplayTitle).IsEqualTo("Nothing selected");
    }

    [Test]
    public async Task The_selection_s_tab_is_not_counted_in_the_cap()
    {
        var (_, side, _) = CreateNarrow(new Row("!4821"));
        side.IsStage = true;
        for (var i = 1; i <= SidePaneViewModel.MaxTabs + 1; i++)
        {
            side.Open(new FakeTab("workitem", i.ToString(System.Globalization.CultureInfo.InvariantCulture)), null);
        }

        await Assert.That(side.Tabs.Count).IsEqualTo(SidePaneViewModel.MaxTabs);
        await Assert.That(side.StripTabs.Count).IsEqualTo(SidePaneViewModel.MaxTabs + 1);
        await Assert.That(side.StripTabs[0]).IsSameReferenceAs(side.Selection);
    }

    [Test]
    public async Task In_a_narrow_window_the_focus_decides_which_tab_the_stage_shows()
    {
        var (panes, side, _) = CreateNarrow(new Row("!4821"));
        side.IsStage = true;
        side.Open(new FakeTab("workitem", "4150"), WorkItemKeyboard.Kind);

        // Opening focuses the side pane: the item shows.
        await Assert.That(side.ShowsItem).IsTrue();
        await Assert.That(side.ShowsSelection).IsFalse();
        await Assert.That(side.Tabs[0].IsShown).IsTrue();
        await Assert.That(side.Selection.IsShown).IsFalse();

        // The detail pane (Esc, h, a click on the selection's tab): the selection shows, its bar in the accent.
        panes.Focus(Pane.Detail);
        await Assert.That(side.ShowsSelection).IsTrue();
        await Assert.That(side.ShowsItem).IsFalse();
        await Assert.That(side.ShowsContent).IsFalse();
        await Assert.That(side.Selection.IsShown).IsTrue();
        await Assert.That(side.Selection.IsPaneFocused).IsTrue();
        await Assert.That(side.Tabs[0].IsShown).IsFalse();
        await Assert.That(side.Tabs[0].IsActive).IsTrue();

        // The list: still the selection, now neutral.
        panes.Focus(Pane.List);
        await Assert.That(side.ShowsSelection).IsTrue();
        await Assert.That(side.Selection.IsPaneFocused).IsFalse();

        // A wide window shows the item beside whatever has the focus.
        side.IsStage = false;
        await Assert.That(side.ShowsSelection).IsFalse();
        await Assert.That(side.ShowsItem).IsTrue();
        await Assert.That(side.Tabs[0].IsShown).IsTrue();
    }

    [Test]
    public async Task Clicking_the_selection_s_tab_focuses_the_detail_pane_or_the_list_when_nothing_is_selected()
    {
        var (panes, side, page) = CreateNarrow(new Row("!4821"));
        side.IsStage = true;
        side.Open(new FakeTab("workitem", "4150"), WorkItemKeyboard.Kind);

        side.Selection.ActivateCommand.Execute(null);
        await Assert.That(panes.Focused).IsEqualTo(Pane.Detail);

        panes.Focus(Pane.Side);
        page.Subject = null;
        side.Selection.ActivateCommand.Execute(null);
        await Assert.That(panes.Focused).IsEqualTo(Pane.List);
    }

    [Test]
    public async Task In_a_narrow_window_the_tab_keys_go_round_the_selection_and_the_items()
    {
        var (panes, side, page) = CreateNarrow(new Row("!4821"));
        side.IsStage = true;
        side.Open(new FakeTab("workitem", "1"), null);
        side.Open(new FakeTab("workitem", "2"), null, focus: false);
        panes.Focus(Pane.Detail);

        // From the selection: the first item, then the second, then the selection again.
        await Assert.That(Move(panes, side, 1)).IsEqualTo(Pane.Side);
        await Assert.That(side.ActiveTab?.Ref.Id).IsEqualTo("1");
        await Assert.That(Move(panes, side, 1)).IsEqualTo(Pane.Side);
        await Assert.That(side.ActiveTab?.Ref.Id).IsEqualTo("2");
        await Assert.That(Move(panes, side, 1)).IsEqualTo(Pane.Detail);
        await Assert.That(side.ShowsSelection).IsTrue();

        // Backwards from the selection: the last item.
        await Assert.That(Move(panes, side, -1)).IsEqualTo(Pane.Side);
        await Assert.That(side.ActiveTab?.Ref.Id).IsEqualTo("2");

        // Nothing selected: the selection's tab gives the focus to the list.
        page.Subject = null;
        await Assert.That(Move(panes, side, 1)).IsEqualTo(Pane.List);

        // Wide: only the items, as before.
        side.IsStage = false;
        panes.Focus(Pane.Side);
        await Assert.That(Move(panes, side, 1)).IsEqualTo(Pane.Side);
        await Assert.That(side.ActiveTab?.Ref.Id).IsEqualTo("1");
        await Assert.That(Move(panes, side, 1)).IsEqualTo(Pane.Side);
        await Assert.That(side.ActiveTab?.Ref.Id).IsEqualTo("2");
    }

    [Test]
    [Arguments(Pane.List)]
    [Arguments(Pane.Detail)]
    [Arguments(Pane.Side)]
    public async Task Crossing_the_threshold_keeps_the_focus_and_the_tab_shown(Pane focused)
    {
        var (panes, side, _) = CreateNarrow(new Row("!4821"));
        side.Open(new FakeTab("workitem", "1"), null);
        side.Open(new FakeTab("workitem", "2"), null);
        side.Activate(side.Tabs[0]);
        panes.Focus(focused);
        var moved = 0;
        panes.FocusMoved += (_, _) => moved++;

        foreach (var stage in new[] { true, false, true, false })
        {
            side.IsStage = stage;
            await Assert.That(panes.Focused).IsEqualTo(focused);
            await Assert.That(side.ActiveTab?.Ref.Id).IsEqualTo("1");
            await Assert.That(side.Keys?.Stage).IsEqualTo(stage);
            await Assert.That(side.ShowsSelection).IsEqualTo(stage && focused != Pane.Side);
        }

        await Assert.That(moved).IsEqualTo(0);
    }

    private static Pane? Move(PaneFocus panes, SidePaneViewModel side, int delta)
    {
        var to = side.MoveTab(delta);
        if (to is { } pane)
        {
            panes.Focus(pane);
        }

        return to;
    }

    private static (PaneFocus Panes, SidePaneViewModel Side, NarrowPage Page) CreateNarrow(Row? selected)
    {
        var panes = new PaneFocus();
        var page = new NarrowPage(panes) { Subject = selected };
        return (panes, new SidePaneViewModel(panes, () => page, MyWorkKeyboard.Kinds), page);
    }

    private static (PaneFocus Panes, SidePaneViewModel Side) Create(Func<string?>? subject = null)
    {
        var panes = new PaneFocus();
        var page = new Page(panes, subject ?? (() => "Subject 1"));
        return (panes, new SidePaneViewModel(panes, () => page, MyWorkKeyboard.Kinds));
    }

    private static string[] Ids(SidePaneViewModel side) => [.. side.Tabs.Select(t => t.Tab.Ref.Id)];

    private sealed class Page(PaneFocus panes, Func<string?> subject) : IPanePage
    {
        public PaneFocus Panes => panes;

        public string? SubjectName => subject();

        public IPaneLinks? Links => null;

        public object? MoveSelection(int delta) => null;

        public bool StartAction(string name) => false;
    }

    private sealed class FakeTab(string kind, string id) : IItemTab
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public ItemRef Ref { get; } = new(kind, id);

        public string Name => $"{kind} {id}";

        public string ShortLabel => id;

        public string? Title => "A title";

        public string IconKey => "Icon.Task";

        public HexColour? IconColour => null;

        public StatusKind Status => StatusKind.Neutral;

        public bool IsLoading => false;

        public string? ErrorText => null;

        public DateTimeOffset? LoadedAt => null;

        public object Content { get; } = new();

        public Task Loaded => Task.CompletedTask;

        public IPaneLinks? Links { get; } = new LinkCursor(_ => Task.CompletedTask);

        public int Shown { get; private set; }

        public bool Disposed { get; private set; }

        public List<string> Started { get; } = [];

        public Task WhenIdleAsync() => Task.CompletedTask;

        public void OnShown() => Shown++;

        public int Hidden { get; private set; }

        public void OnHidden() => Hidden++;

        public void Refresh()
        {
        }

        public bool StartAction(string name)
        {
            Started.Add(name);
            return true;
        }

        public void Dispose()
        {
            Disposed = true;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Disposed)));
        }
    }

    private sealed class NarrowPage(PaneFocus panes) : INotifyPropertyChanged, IPanePage
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public PaneFocus Panes => panes;

        public IPaneSubject? Subject
        {
            get;
            set
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Subject)));
            }
        }

        public string? SubjectName => Subject?.SubjectName;

        public IPaneLinks? Links => null;

        public object? MoveSelection(int delta) => null;

        public bool StartAction(string name) => false;
    }

    private sealed class Row(string name, string? id = null) : IPaneSubject
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public ItemRef Ref => new("test", id ?? name);

        public string SubjectName => name;

        public string ShortLabel => id ?? name;

        public string? Title
        {
            get => field ?? $"Title of {name}";
            set
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }

        public string IconKey => "Icon.PullRequest";

        public HexColour? IconColour => null;

        public StatusKind Status => StatusKind.Neutral;
    }
}
