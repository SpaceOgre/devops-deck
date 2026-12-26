using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// The main area while a side tab's item has it: the item takes the page's list and detail area, and what the detail pane
/// showed, the page's selection, is a tab beside it (<see cref="SidePaneViewModel.Selection"/>). The page stays the page
/// shown, its list only hidden. Moving another tab over adds a step; <see cref="Back"/> takes the last one away and puts
/// the tabs, the one shown and the focus back as they were. Holds no Avalonia types.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The item is the same tab, with its content: moving it there or back reads nothing again.</item>
/// <item>It counts in <see cref="SidePaneViewModel.MaxTabs"/> as it did beside.</item>
/// <item>Another page, or a changed connection, leaves the main area first (<see cref="Leave"/>), so a page always comes
/// back in the normal layout. Nothing of it is saved.</item>
/// </list>
/// To the key router it is the selection's page while it has the main area (<see cref="PaneKeyMap.BackTo"/>).
/// </remarks>
public sealed partial class MainItemViewModel : ObservableObject, IPanePage
{
    private readonly SidePaneViewModel _side;
    private readonly Func<IPanePage?> _page;

    // The moves so far, the last one last: each with what was shown before it.
    private readonly List<Step> _steps = [];

    internal MainItemViewModel(SidePaneViewModel side, Func<IPanePage?> page)
    {
        _side = side;
        _page = page;
    }

    // How the window was before a move. Tabs closed since are left out when it is put back.
    private sealed record Step(
        SidePaneTab Moved, SidePaneTab? Previous, IReadOnlyList<SidePaneTab> Order, SidePaneTab? Shown, bool ShowedPage, Pane Focused, Pane SideReturn, Action? RestorePlaces);

    /// <summary>The title of the page shown (<c>Sprints</c>), for the way back; set by the shell.</summary>
    public Func<string?>? PageTitle { get; set; }

    /// <summary>
    /// The page that lists an item now, with the filters it has, or null: decided from what that page holds, never with a
    /// request. Set by the shell.
    /// </summary>
    public Func<ItemRef, ItemListPage?>? ListPageOf { get; set; }

    /// <summary>
    /// Asked before a move: remembers the scroll places on screen, and gives what puts back those the move itself changed
    /// (a wider pane's content may be too short for its place). Set by the window.
    /// </summary>
    public Func<Action>? RememberPlaces { get; set; }

    /// <summary>The tab whose item has the main area, or null in the normal layout.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(Tab), nameof(Content), nameof(SubjectName), nameof(LoadingText))]
    public partial SidePaneTab? Active { get; private set; }

    public bool IsShown => Active is not null;

    public IItemTab? Tab => Active?.Tab;

    /// <summary>The item's content (the slice's detail view model), which the shell's view map draws.</summary>
    public object? Content => Active?.Tab.Content;

    public PaneFocus Panes => _side.Panes;

    public string? SubjectName => Active?.Tab.Name;

    public IPaneLinks? Links => Active?.Tab.Links;

    public bool ShowsLoading => Active?.Tab is { IsLoading: true, LoadedAt: null };

    public string? LoadingText => Active is { } active ? $"Loading {active.Tab.Name}…" : null;

    public bool ShowsContent => Active?.Tab.LoadedAt is not null;

    public string? ErrorText => Refusal is null ? Active?.Tab.ErrorText : null;

    /// <summary>What is shown in place of an item this person may not see, else null.</summary>
    public ItemRefusal? Refusal => Active?.Refusal;

    /// <summary>What going back shows: the page's name, or the item that had the main area before this one.</summary>
    public string? BackText => _steps is [.., var step] ? step.Previous?.Tab.Name ?? PageTitle?.Invoke() ?? "the page" : null;

    /// <summary><c>Show in Pull requests</c> while that page's list has the item, else null.</summary>
    public string? ShowInText => ListPage is { } page ? $"Show in {page.Title}" : null;

    /// <summary>The way back as the screen reader says it: <c>Back to Sprints</c>.</summary>
    public string? BackName => BackText is { } text ? $"Back to {text}" : null;

    private ItemListPage? ListPage => Active is { } active ? ListPageOf?.Invoke(active.Tab.Ref) : null;

    /// <summary>
    /// The side pane's strip: the item tabs, after the selection's tab in a narrow window. While an item has the main area:
    /// the items that had it before, the selection's tab, the others; in a narrow window that item is first.
    /// </summary>
    internal IEnumerable<StripTab> Strip()
    {
        var narrow = _side is { IsStage: true, HasTabs: true };
        if (Active is not { } main)
        {
            return narrow ? _side.Tabs.Prepend<StripTab>(_side.Selection) : _side.Tabs;
        }

        var earlier = _steps.Select(s => s.Previous).ToHashSet();
        IEnumerable<StripTab> page = _side.HasSelectionBeside ? [_side.Selection] : [];
        var strip = _side.Tabs.Where(earlier.Contains).Concat(page).Concat(_side.Tabs.Where(t => !earlier.Contains(t)));
        return narrow ? strip.Prepend(main) : strip;
    }

    /// <summary>The tabs whose views are kept as they are: going back shows them with their scroll places.</summary>
    internal IEnumerable<SidePaneTab> Kept => _steps.SelectMany(s => new[] { s.Moved, s.Previous, s.Shown }).OfType<SidePaneTab>().Distinct();

    /// <summary>Gives the main area to <paramref name="tab"/>'s item and focuses it; false when the tab is not beside.</summary>
    public bool Move(SidePaneTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!_side.Tabs.Contains(tab))
        {
            return false;
        }

        Panes.EndExpansion();
        var page = _page();
        if (page?.Subject is not null && !IsShown)
        {
            // The row stays while its list is hidden: it is the user's own from now on, not one chosen automatically that a
            // new first row would replace.
            page.MoveSelection(0);
        }

        _steps.Add(new Step(tab, Active, [.. _side.Tabs], _side.Active, _side.IsSelectionShown, Panes.Focused, Panes.SideReturn, RememberPlaces?.Invoke()));

        // The page's selection takes the item's place beside (after a first move), or the item that had the main area.
        var previous = Active;
        List<SidePaneTab> order = [.. _side.Tabs.Where(t => t != tab)];
        if (previous is not null)
        {
            order.Insert(0, previous);
        }

        var shown = previous ?? (page?.Subject is not null ? null : _side.Active != tab ? _side.Active : order.FirstOrDefault());
        _side.Arrange(tab, order, shown, showsPage: previous is null, show: true);
        Panes.Focus(Pane.Detail);
        return true;
    }

    /// <summary>Goes back one step: the tabs, the one shown and the focus as they were before the last move. False without one.</summary>
    [RelayCommand]
    public void Back() => Back(show: true);

    /// <summary>
    /// Back to the page in one go, however many items were moved. <paramref name="show"/> false: the caller shows the side
    /// pane's tab itself (another page is about to be shown), so nothing is read for it here.
    /// </summary>
    public void Leave(bool show = true)
    {
        while (_steps.Count > 1)
        {
            _steps[^1].RestorePlaces?.Invoke();
            _steps.RemoveAt(_steps.Count - 1);
        }

        Back(show);
    }

    /// <summary>Goes back one step and closes the item (Ctrl+W, its tab's close button in a narrow window).</summary>
    public void Close()
    {
        if (Active is { } active)
        {
            Back(show: true);
            _side.Close(active);
        }
    }

    /// <summary>Goes to the page that lists the item, with it selected (the bar's link).</summary>
    [RelayCommand]
    public void ShowInList()
    {
        if (ListPage is { } page)
        {
            page.Show();
            return;
        }

        // The list changed since the link was drawn.
        if (Active is { } active)
        {
            Panes.Notice = $"{active.Tab.Name} is no longer in that page's list.";
        }

        RaiseBar();
    }

    /// <summary>The item has no selection to move: j/k move its link cursor.</summary>
    public object? MoveSelection(int delta) => null;

    public bool StartAction(string name) => Active?.Tab.StartAction(name) ?? false;

    /// <summary>A tab was closed: a step that went through it goes with it, so going back skips it.</summary>
    internal void Forget(SidePaneTab tab)
    {
        for (var at = _steps.FindIndex(s => s.Previous == tab); at > 0; at = _steps.FindIndex(s => s.Previous == tab))
        {
            _steps[at] = _steps[at - 1] with { Moved = _steps[at].Moved };
            _steps.RemoveAt(at - 1);
            if (_steps[at - 1].Previous == _steps[at - 1].Moved)
            {
                _steps.RemoveAt(at - 1);
            }
        }

        RaiseBar();
    }

    internal void Set(SidePaneTab? tab) => Active = tab;

    /// <summary>The bar's texts: the way back, and whether a page's list has the item.</summary>
    internal void RaiseBar()
    {
        OnPropertyChanged(nameof(BackText));
        OnPropertyChanged(nameof(BackName));
        OnPropertyChanged(nameof(ShowInText));
    }

    /// <summary>What the footer shows of the item, or null in the normal layout.</summary>
    internal MainItemFacts? Facts() =>
        Active?.Tab is { } tab ? new MainItemFacts(tab.Name, tab.FooterKeys, tab.EscHint, tab.HasLinkKeys, tab.HasBrowserPage) : null;

    private void Back(bool show)
    {
        if (_steps is not [.., var step] || Active is not { } moved)
        {
            return;
        }

        Panes.EndExpansion();
        _steps.RemoveAt(_steps.Count - 1);
        List<SidePaneTab> open = [moved, .. _side.Tabs];
        _ = step.Previous is { } previous && open.Remove(previous);

        // The order they had, then the ones opened since.
        List<SidePaneTab> order = [.. step.Order.Where(open.Contains), .. open.Where(t => !step.Order.Contains(t))];
        var shown = step.Shown is { } was && order.Contains(was) ? was : step.ShowedPage ? null : moved;
        _side.Arrange(step.Previous, order, shown, step.ShowedPage, show);

        // It was shown when the item was moved from it.
        Panes.SetSideHidden(false, Panes.Focused);
        Panes.Restore(step.Focused, step.SideReturn);
        step.RestorePlaces?.Invoke();
    }

    partial void OnActiveChanged(SidePaneTab? oldValue, SidePaneTab? newValue)
    {
        oldValue?.Tab.PropertyChanged -= OnTabChanged;
        newValue?.Tab.PropertyChanged += OnTabChanged;
        RaiseItem();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IItemTab.Name):
                OnPropertyChanged(nameof(SubjectName));
                OnPropertyChanged(nameof(LoadingText));
                Panes.Main = Facts();
                break;
            case nameof(IItemTab.Ref):
                RaiseBar();
                break;
            case nameof(IItemTab.FooterKeys) or nameof(IItemTab.EscHint):
                Panes.Main = Facts();
                break;
            case nameof(IItemTab.IsLoading) or nameof(IItemTab.LoadedAt) or nameof(IItemTab.ErrorText):
                RaiseItem();
                RaiseBar();
                break;
        }
    }

    internal void RaiseItem()
    {
        OnPropertyChanged(nameof(ShowsLoading));
        OnPropertyChanged(nameof(ShowsContent));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(Refusal));
    }
}

/// <summary>A page whose list has an item now (<see cref="MainItemViewModel.ListPageOf"/>).</summary>
/// <param name="Title">The page's name: <c>Pull requests</c>.</param>
/// <param name="Show">Shows the page with the item selected.</param>
public sealed record ItemListPage(string Title, Action Show);

/// <summary>A page whose list may hold an item, as the shell asks it for "Show in Pull requests".</summary>
public interface IItemListPage
{
    /// <summary>Whether the rows the page shows, with its filters, hold <paramref name="item"/>. Reads nothing.</summary>
    bool Lists(ItemRef item);

    /// <summary>Selects <paramref name="item"/>'s row; false when it has none.</summary>
    bool SelectItem(ItemRef item);
}
