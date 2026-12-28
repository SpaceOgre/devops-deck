using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>A choice of the Sprints page's view switcher.</summary>
/// <param name="View">Sprints or Backlog.</param>
/// <param name="Name">How the switcher shows it.</param>
public sealed record SprintsViewOption(SprintsPageView View, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Sprints page, in one of two views chosen by the switcher above the list (remembered in settings, as the Pipelines
/// page's): Sprints, the whole team's work in the relevant sprints (releasing, test, development), one group per sprint
/// with each story above its tasks and bugs, the scope (Everyone or Mine) and filters above the list; or Backlog
/// (<see cref="BacklogBoard"/>), the stories in no sprint and those of the current and coming sprints in backlog order.
/// Each view has its own selection and the selected work item's detail pane on the right (the Work items slice's, with its
/// actions); the keys, the footer and the palette follow the view shown, and only the shown view's list is read.
/// </summary>
public sealed class SprintsViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IWorkItemPage, IPanePage, IItemListPage, IHoldsSend, IDisposable
{
    /// <summary><c>--action filter:&lt;field&gt;=&lt;value&gt;</c>: sprint, assignee, type, state or text (empty removes it).</summary>
    public const string FilterActionPrefix = "filter:";

    /// <summary><c>--action scope:everyone</c> or <c>scope:mine</c>.</summary>
    public const string ScopeActionPrefix = "scope:";

    public const string ClearFiltersAction = "clear-filters";

    /// <summary>Shows the filter pickers (for a screenshot).</summary>
    public const string ShowFiltersAction = "show-filters";

    /// <summary><c>--action select-work-item</c> selects the first row; <c>select-work-item:4140</c> that work item.</summary>
    public const string SelectAction = "select-work-item";

    /// <summary><c>--action view:sprints</c> or <c>view:backlog</c>: shows that view.</summary>
    public const string ViewAction = "view:";

    /// <summary><c>--action backlog-group:Sprint 25</c> (or <c>:backlog</c>): opens or closes that group of the Backlog view.</summary>
    public const string GroupAction = "backlog-group:";

    /// <summary><c>--action plan-sprint:&lt;sprint key&gt;</c>: opens Plan with that sprint on the right.</summary>
    public const string PlanSprintAction = "plan-sprint:";

    /// <summary><c>--action expand-all</c>: the Backlog view shows every story's tasks and bugs.</summary>
    public const string ExpandAllAction = "expand-all";

    /// <summary><c>--action collapse-all</c>: the Backlog view hides every story's tasks and bugs.</summary>
    public const string CollapseAllAction = "collapse-all";

    /// <summary><c>--action drop-line:4140</c>: the Backlog view's drop line for the selected story, above that row.</summary>
    public const string DropLineAction = "drop-line:";

    /// <summary><c>--action level:Epics</c>: the Backlog view on that level.</summary>
    public const string LevelAction = "level:";

    /// <summary><c>--action levels</c>: the Backlog view's level chooser, open.</summary>
    public const string LevelsAction = "levels";

    /// <summary><c>--action show-finished</c>: ticks or unticks the level's completed and removed items.</summary>
    public const string ShowFinishedAction = "show-finished";

    private readonly SettingsStore _settings;
    private readonly ActiveConnection _connection;
    private readonly TimeProvider _time;
    private bool _isShown;
    private Task? _readingBacklog;

    /// <param name="connection">The connection whose team it shows.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    public SprintsViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _settings = services.Settings;
        _connection = connection;
        _time = services.Time;
        Panes = panes ?? new PaneFocus();
        Board = new SprintBoard(connection, services, Panes.Opener);
        Levels = new BacklogLevels(connection, services, Panes.Opener);
        Plan = new PlanBoard(connection, services, Panes.Opener);
        Filters = new SprintFilterBar(Board, services.Settings);
        ListPane = new ListPaneWidth(services.Settings);
        Board.Detail.Selection.SelectionChanged += OnSelectionChanged;
        Levels.SelectionChanged += OnSelectionChanged;
        Levels.PropertyChanged += OnLevelsChanged;
        Board.PropertyChanged += OnBoardChanged;
        Levels.Scope = Plan.Scope = Board.Scope;
        Levels.Text = Plan.Text = Board.Filter.Text;
        Plan.SelectionChanged += OnSelectionChanged;
        Plan.Draft.Changed += OnDraftChanged;
        Plan.Moved += OnPlanMoved;
        Plan.PropertyChanged += OnPlanChanged;
        Levels.Requirement.PlanRequested += OnPlanRequested;

        Views = new PageViews(Panes, index => SelectedView = ViewOptions[index], [.. ViewOptions.Select(o => o.Name)]);

        OnDraftChanged(this, EventArgs.Empty);

        // A saved value the app does not offer (a hand-edited or newer file) opens the Sprints view.
        SelectedView = ViewOptions.FirstOrDefault(o => o.View == _settings.Current.SprintsOptions.View) ?? ViewOptions[0];
    }

    /// <summary>The Backlog view's levels and which is shown.</summary>
    public BacklogLevels Levels { get; }

    /// <summary>The Backlog view's list on the level shown, and its pane.</summary>
    public BacklogBoard Backlog => Levels.Board;

    /// <summary>The views as tabs in the toolbar's title place (Ctrl+1, Ctrl+2).</summary>
    public PageViews Views { get; }

    /// <summary>The Plan view: two sides and the draft.</summary>
    public PlanBoard Plan { get; }

    /// <summary>The views: Sprints, Backlog, Plan.</summary>
    public IReadOnlyList<SprintsViewOption> ViewOptions { get; } =
    [
        new(SprintsPageView.Sprints, "Sprints"),
        new(SprintsPageView.Backlog, "Backlog"),
        new(SprintsPageView.Plan, "Plan"),
    ];

    /// <summary>The view shown; a change is saved in settings, so the page opens on it next time.</summary>
    public SprintsViewOption SelectedView
    {
        get;
        set
        {
            if (value is null || !SetProperty(ref field, value))
            {
                return;
            }

            Views.Select(ViewOptions.ToList().IndexOf(value));
            if (_settings.Current.SprintsOptions.View != value.View)
            {
                _settings.Update(s => s with { Sprints = s.SprintsOptions with { View = value.View } });
            }

            ShowView();
            OnPropertyChanged(nameof(IsSprintsView));
            OnPropertyChanged(nameof(IsBacklogView));
            OnPropertyChanged(nameof(IsPlanView));
            OnPropertyChanged(nameof(HasList));
            OnPropertyChanged(nameof(Detail));
            OnSelectionChanged(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether the Sprints view (the relevant sprints' work) is shown.</summary>
    public bool IsSprintsView => SelectedView.View is not (SprintsPageView.Backlog or SprintsPageView.Plan);

    /// <summary>Whether the Backlog view is shown.</summary>
    public bool IsBacklogView => SelectedView.View == SprintsPageView.Backlog;

    /// <summary>Whether the Plan view is shown.</summary>
    public bool IsPlanView => SelectedView.View == SprintsPageView.Plan;

    /// <summary>The Plan view takes the whole page: it has no list beside a detail pane.</summary>
    public bool HasList => !IsPlanView;

    /// <summary>The shown view's detail pane: what the keys, the footer and the palette act on.</summary>
    public WorkItemDetailViewModel Detail => IsBacklogView ? Backlog.Detail : Board.Detail;

    public SprintBoard Board { get; }

    /// <summary>The scope and filter bar above the list.</summary>
    public SprintFilterBar Filters { get; }

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    /// <summary>Which pane has the focus: the list or the detail pane (the window's).</summary>
    public PaneFocus Panes { get; }

    /// <inheritdoc />
    public ProjectSwitch? Projects => Panes.Projects;

    /// <summary>What the keys act on: the selected work item (<c>Task 4136</c>), or null.</summary>
    public string? SubjectName => IsPlanView ? Plan.Selected?.Item.Name ?? "Plan" : Detail.Selected?.Name;

    /// <summary>The selected row, for the side pane's selection tab in a narrow window.</summary>
    public IPaneSubject? Subject => IsPlanView ? null : Detail.Selected;

    public void ClaimSelection() => Detail.Selection.Claim();

    /// <summary>The selection's detail pane, whose commands the palette lists.</summary>
    public object? SubjectContent => IsPlanView || Detail.Selected is null ? null : Detail;

    /// <summary>The work item pane's links (its parent).</summary>
    public IPaneLinks? Links => !IsPlanView && Detail.HasSelection ? Detail.Links : null;

    WorkItemDetailViewModel? IWorkItemPage.WorkItemDetail => IsPlanView ? null : Detail;

    /// <summary>Moves the selection by <paramref name="delta"/> rows across the groups; returns the new row.</summary>
    public object? MoveSelection(int delta) => IsPlanView ? Plan.MoveSelection(delta) : Detail.MoveSelection(delta);

    /// <inheritdoc />
    public bool Lists(ItemRef item) =>
        !IsPlanView && (IsBacklogView ? Backlog.VisibleRows() : Board.VisibleRows()).Any(r => ((IPaneSubject)r).Ref == item);

    /// <inheritdoc />
    public bool SelectItem(ItemRef item) => !IsPlanView && Select(":" + item.Id);

    /// <inheritdoc />
    public bool FoldSelection(int direction) =>
        IsPlanView ? Plan.Fold(direction) : IsBacklogView ? Backlog.Fold(direction) : Board.Fold(direction);

    /// <summary>
    /// Alt+Up, Alt+Down, Alt+Home, Alt+End in the Backlog view: the selected story's place among the stories of its group;
    /// why it cannot be changed is the footer's notice. Elsewhere the keys are not the page's.
    /// </summary>
    public bool MoveRow(int places)
    {
        if (IsPlanView)
        {
            Plan.Reorder(places);
            return true;
        }

        if (!IsBacklogView)
        {
            return false;
        }

        if (Backlog.MoveStory(places) is { } why)
        {
            Panes.Notice = why;
        }

        return true;
    }

    /// <inheritdoc />
    public bool HasUnsent => Levels.HasUnsentMove || Plan.IsSending;

    /// <inheritdoc />
    public string Unsent => Plan.IsSending ? "the plan that is being sent" : Levels.UnsentMoves;

    /// <inheritdoc />
    public string? Progress => Plan.IsSending ? Plan.SendProgress : null;

    /// <inheritdoc />
    public string? InFlight => Plan.IsSending ? Plan.SendingItem : null;

    /// <inheritdoc />
    public event EventHandler? ProgressChanged;

    private void OnPlanChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlanBoard.SendProgress))
        {
            ProgressChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public async Task<bool> SendNowAsync()
    {
        // A send of the plan under way is waited for; the draft itself is never sent by a close.
        var planned = true;
        try
        {
            await Plan.Sending;
        }
        catch (Exception ex) when (ex is Shared.Actions.ActionFailedException or Shared.Actions.ActionNotSentException)
        {
            planned = false;
        }

        return await Levels.FlushMovesAsync() && planned;
    }

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter by title or id").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    /// <inheritdoc />
    public void OnShowing()
    {
        var saved = _settings.Current.SprintsOptions;
        SelectedView = ViewOptions.FirstOrDefault(o => o.View == saved.View) ?? SelectedView;
        Filters.SetScope(saved.Scope);
    }

    public void OnShown()
    {
        _isShown = true;
        ShowView();
    }

    public void OnHidden()
    {
        _isShown = false;
        ShowView();
    }

    public void Refresh()
    {
        if (IsPlanView)
        {
            Plan.Refresh();
        }
        else if (IsBacklogView)
        {
            Backlog.Refresh();
        }
        else
        {
            Board.Refresh();
        }
    }

    public async Task WhenLoadedAsync()
    {
        await (IsPlanView ? Plan.WhenLoadedAsync() : IsBacklogView ? Levels.WhenLoadedAsync() : Board.WhenLoadedAsync());
        await (_readingBacklog ?? Task.CompletedTask);
    }

    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(ViewAction, StringComparison.OrdinalIgnoreCase))
        {
            var wanted = name[ViewAction.Length..].Trim();
            if (ViewOptions.FirstOrDefault(o => string.Equals(o.View.ToString(), wanted, StringComparison.OrdinalIgnoreCase)) is not { } option)
            {
                return false;
            }

            SelectedView = option;
            return true;
        }

        if (name.StartsWith(PlanSprintAction, StringComparison.OrdinalIgnoreCase))
        {
            SelectedView = ViewOptions[^1];
            Plan.ShowOnRight(name[PlanSprintAction.Length..].Trim());
            return true;
        }

        if (IsPlanView && StartPlanAction(name) is { } planned)
        {
            return planned;
        }

        if (name.StartsWith(LevelAction, StringComparison.OrdinalIgnoreCase))
        {
            if (!Levels.Show(name[LevelAction.Length..].Trim()))
            {
                return false;
            }

            SelectedView = ViewOptions.First(o => o.View == SprintsPageView.Backlog);
            return true;
        }

        if (name.StartsWith(GroupAction, StringComparison.OrdinalIgnoreCase))
        {
            return IsBacklogView && Backlog.ToggleGroup(name[GroupAction.Length..].Trim());
        }

        if (name.StartsWith(FilterActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!SprintFilterRules.TryApply(name[FilterActionPrefix.Length..], Board.Filter, out var filter))
            {
                return false;
            }

            Board.Filter = filter;
            return true;
        }

        if (name.StartsWith(ScopeActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<SprintsScope>(name[ScopeActionPrefix.Length..].Trim(), ignoreCase: true, out var scope) || !Enum.IsDefined(scope))
            {
                return false;
            }

            Filters.SetScope(scope);
            return true;
        }

        if (name.StartsWith(SelectAction, StringComparison.OrdinalIgnoreCase))
        {
            return Select(name[SelectAction.Length..]);
        }

        // --action drop-line:4140 shows where the selected story would land above that row (for a screenshot): nothing is sent.
        if (name.StartsWith(DropLineAction, StringComparison.OrdinalIgnoreCase))
        {
            if (!IsBacklogView || Detail.Selected is not { } dragged
                || !int.TryParse(name[DropLineAction.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var over))
            {
                return false;
            }

            Backlog.Drop = Backlog.DropAt(dragged.Id, over, lowerHalf: false);
            return Backlog.Drop is not null;
        }

        if (IsPlanView && !string.Equals(name, ClearFiltersAction, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        switch (name.ToLowerInvariant())
        {
            case ReorderBacklogStory.Up when IsBacklogView:
                return MoveRow(BacklogOrder.Up);
            case ReorderBacklogStory.Down when IsBacklogView:
                return MoveRow(BacklogOrder.Down);
            case ReorderBacklogStory.Top when IsBacklogView:
                return MoveRow(BacklogOrder.Top);
            case ReorderBacklogStory.Bottom when IsBacklogView:
                return MoveRow(BacklogOrder.Bottom);
            case NewStory.ActionName when IsBacklogView:
                _ = Backlog.CreateStory();
                return true;
            case LevelsAction when IsBacklogView && Levels.HasChoice:
                Levels.IsOpen = true;
                return true;
            case ShowFinishedAction when IsBacklogView && Backlog.FinishedText is not null:
                Backlog.ShowsFinished = !Backlog.ShowsFinished;
                return true;
            case ExpandAllAction when IsBacklogView:
                Backlog.ExpandAll();
                return true;
            case CollapseAllAction when IsBacklogView:
                Backlog.CollapseAll();
                return true;
            case ExpandAllAction:
                Board.ExpandAll();
                return true;
            case CollapseAllAction:
                Board.CollapseAll();
                return true;
            case ClearFiltersAction:
                Filters.Clear();
                return true;
            case ShowFiltersAction:
                Filters.IsExpanded = true;
                return true;
            default:
                return Detail.StartAction(name);
        }
    }

    public void Dispose()
    {
        Board.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        Levels.SelectionChanged -= OnSelectionChanged;
        Levels.PropertyChanged -= OnLevelsChanged;
        Board.PropertyChanged -= OnBoardChanged;
        Plan.SelectionChanged -= OnSelectionChanged;
        Plan.Draft.Changed -= OnDraftChanged;
        Plan.Moved -= OnPlanMoved;
        Plan.PropertyChanged -= OnPlanChanged;
        Levels.Requirement.PlanRequested -= OnPlanRequested;
        Plan.Dispose();
        Filters.Dispose();
        Board.Dispose();
        Levels.Dispose();
    }

    // The --action names of the Plan view; null for a name that is not one.
    private bool? StartPlanAction(string name)
    {
        var at = name.IndexOf(':', StringComparison.Ordinal);
        var (verb, rest) = at < 0 ? (name, string.Empty) : (name[..at], name[(at + 1)..].Trim());
        var side = Plan.ActiveSide;
        PlanRow? Row() => int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? Plan.Left.Rows.Concat(Plan.Right.Rows).FirstOrDefault(r => r.Id == id)
            : rest.Length == 0 ? Plan.Selected : null;
        switch (verb.ToLowerInvariant())
        {
            case "plan-left":
                return Plan.Show(Plan.Left, rest);
            case "plan-right":
                return Plan.Show(Plan.Right, rest);
            case "plan-chooser":
                var chosen = string.Equals(rest, "right", StringComparison.OrdinalIgnoreCase) ? Plan.Right : Plan.Left;
                Plan.Activate(chosen);
                chosen.IsChooserOpen = true;
                return true;
            case SelectAction:
                if (Row() is not { } selected || Plan.SideOf(selected) is not { } holding)
                {
                    return false;
                }

                Plan.Activate(holding);
                holding.Selection.SelectRow(selected);
                return true;
            case "plan-tick":
                if (Row() is not { IsStory: true } ticked)
                {
                    return false;
                }

                Plan.Tick(ticked);
                return true;
            case "plan-move":
                Plan.MoveAcross();
                return true;
            case "plan-expand":
                if (Row() is not { CanFold: true } opened)
                {
                    return false;
                }

                if (!opened.IsOpen)
                {
                    Plan.ToggleFold(opened);
                }

                return true;
            case CopyActions.IdName:
                return Plan.CopySelected(link: false);
            case CopyActions.LinkName:
                return Plan.CopySelected(link: true);
            case MenuEntry.OpenAction:
                return Plan.OpenSelected(inBrowser: true);
            case "plan-review" when side is not null:
                _ = Plan.ReviewAsync();
                return true;
            default:
                return null;
        }
    }

    // "" selects the first row shown; ":4140" (or ":#4140") that work item.
    private bool Select(string rest)
    {
        var rows = IsBacklogView ? Backlog.VisibleRows() : Board.VisibleRows();
        WorkItemRowViewModel? row;
        if (rest.Length == 0)
        {
            row = rows.Count > 0 ? rows[0] : null;
        }
        else if (rest[0] == ':' && int.TryParse(rest[1..].TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            row = rows.FirstOrDefault(r => r.Id == id);
            if (row is null && IsBacklogView && Backlog.Reveal(id))
            {
                // A task or bug under a closed story: its story opens, so the selection shows.
                row = Backlog.VisibleRows().FirstOrDefault(r => r.Id == id);
            }
        }
        else
        {
            return false;
        }

        if (row is null)
        {
            return false;
        }

        Detail.Selection.SelectRow(row);
        return true;
    }

    // Only the shown view's list is read (and polled). The Sprints view reads the team's backlog settings once, for Move to
    // sprint (the Backlog view's list reads them with every refresh).
    private void ShowView()
    {
        if (Levels is null)
        {
            return;
        }

        Board.IsPageVisible = _isShown && IsSprintsView;
        Levels.IsPageVisible = _isShown && IsBacklogView;
        Plan.IsPageVisible = _isShown && IsPlanView;
        if (_isShown && IsSprintsView && TeamBacklog.Known(_connection) is null && _readingBacklog is null)
        {
            _readingBacklog = ReadBacklogSettingsAsync();
        }
    }

    private async Task ReadBacklogSettingsAsync()
    {
        try
        {
            // Null: it could not be read; Move to sprint stays off with its reason, and the next show reads it again.
            if (await TeamBacklog.TryEnsureAsync(_connection, _time, CancellationToken.None) is not null)
            {
                Board.BacklogSettingsRead();
                Board.Detail.ActionsChanged();
            }
        }
        finally
        {
            _readingBacklog = null;
        }
    }

    // The page's scope and text filter apply to the Backlog view too.
    private void OnBoardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SprintBoard.Scope))
        {
            Levels.Scope = Plan.Scope = Board.Scope;
        }
        else if (e.PropertyName == nameof(SprintBoard.Filter))
        {
            Levels.Text = Plan.Text = Board.Filter.Text;
        }
    }

    // "4 not sent" on the Plan tab, in every view.
    private void OnDraftChanged(object? sender, EventArgs e) => Views.Tabs[^1].Badge =
        Plan.Draft.IsEmpty ? null : $"{Plan.Draft.Count.ToString(CultureInfo.InvariantCulture)} not sent";

    private void OnPlanRequested(object? sender, string key) => StartAction(PlanSprintAction + key);

    // The other views show the moves at once and read their lists again.
    private void OnPlanMoved(object? sender, IReadOnlyList<MovedItem> items) => Levels.Requirement.Moved(items);

    // Another level: the view, the keys and the palette are about its board now.
    private void OnLevelsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BacklogLevels.Board))
        {
            OnPropertyChanged(nameof(Backlog));
            OnPropertyChanged(nameof(Detail));
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(Subject));

        // Nothing left to show (a filter hid every row): the keys go back to the list.
        OnPropertyChanged(nameof(SubjectContent));
        OnPropertyChanged(nameof(Links));
        if (_isShown && !IsPlanView && !Detail.HasSelection && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }
}
