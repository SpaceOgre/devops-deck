using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>A choice of the scope switcher.</summary>
/// <param name="Scope">Everyone or Mine.</param>
/// <param name="Name">How the switcher shows it.</param>
public sealed record PipelineRunScopeOption(PipelineRunScope Scope, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A choice of the window picker.</summary>
/// <param name="Days">7, 30 or 90.</param>
/// <param name="Name">How the picker shows it: <c>Last 30 days</c>.</param>
public sealed record PipelineRunWindowOption(int Days, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A view of the page.</summary>
/// <param name="View">Runs or Pipelines.</param>
/// <param name="Name">How its tab shows it.</param>
public sealed record PipelinesViewOption(PipelinesPageView View, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Pipelines page, in one of two views chosen by the tabs above the list (remembered in settings): Runs, the
/// project's recent runs (Everyone, or Mine) with the filter bar above the list and the selected run's detail pane on the
/// right, the same pane and actions as on home; or Pipelines
/// (<see cref="PipelineListPanel"/>), one row per pipeline by folder with its latest run, and the selected pipeline's pane.
/// Each view has its own selection; the keys, the footer and the palette follow the view shown, and only the shown view's
/// list is read.
/// </summary>
public sealed class PipelinesViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IPipelineRunPage, IPanePage, IItemListPage, IDisposable
{
    /// <summary><c>--action filter:&lt;field&gt;=&lt;value&gt;</c> sets a filter (an empty value removes it).</summary>
    public const string FilterActionPrefix = "filter:";

    public const string ClearFiltersAction = "clear-filters";

    /// <summary>Shows the filter pickers (for a screenshot).</summary>
    public const string ShowFiltersAction = "show-filters";

    /// <summary><c>--action view:runs</c> or <c>view:pipelines</c>: shows that view.</summary>
    public const string ViewAction = "view:";

    private readonly SettingsStore _settings;
    private bool _isShown;

    /// <param name="connection">The connection whose runs it shows.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    public PipelinesViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _settings = services.Settings;
        Panes = panes ?? new PaneFocus();
        Panel = new ProjectPipelineRunPanel(connection, services, _settings.Current.PipelineRunOptions.Scope, Panes.Opener);
        Panel.Detail.Selection.SelectionChanged += OnSelectionChanged;
        Panel.Detail.IsPaneFocused = () => Panes.IsDetailFocused;
        Panel.PropertyChanged += OnPanelChanged;
        Filters = new PipelineRunFilterBar(Panel);
        ListPane = new ListPaneWidth(services.Settings);
        SelectedScope = ScopeOf(Panel.Scope);
        SelectedWindow = WindowOptions.First(o => o.Days == Panel.WindowDays);
        PipelineList = new PipelineListPanel(connection, services, Panes.Opener);
        Views = new PageViews(Panes, i => SelectedView = ViewOptions[i], [.. ViewOptions.Select(o => o.Name)]);
        PipelineList.Detail.Selection.SelectionChanged += OnSelectionChanged;
        PipelineList.Detail.Selection.SelectedRowChanged += OnSelectedPipelineChanged;
        Panel.Detail.PropertyChanged += OnRunDetailChanged;

        // A saved value the app does not offer (a hand-edited or newer file) opens the Runs view.
        SelectedView = ViewOptions.FirstOrDefault(o => o.View == _settings.Current.PipelineRunOptions.View) ?? ViewOptions[0];
    }

    /// <summary>The views as the toolbar's tabs and Ctrl+1, Ctrl+2 choose them.</summary>
    public PageViews Views { get; }

    /// <summary>The Pipelines view's list and pane.</summary>
    public PipelineListPanel PipelineList { get; }

    /// <summary>The page's views: Runs, Pipelines.</summary>
    public IReadOnlyList<PipelinesViewOption> ViewOptions { get; } =
    [
        new(PipelinesPageView.Runs, "Runs"),
        new(PipelinesPageView.Pipelines, "Pipelines"),
    ];

    /// <summary>The view shown; a change is saved in settings, so the page opens on it next time.</summary>
    public PipelinesViewOption SelectedView
    {
        get;
        set
        {
            if (value is null || !SetProperty(ref field, value))
            {
                return;
            }

            Views.Select(ViewOptions.TakeWhile(o => o != value).Count());
            if (_settings.Current.PipelineRunOptions.View != value.View)
            {
                _settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { View = value.View } });
            }

            ShowView();
            OnPropertyChanged(nameof(IsRunsView));
            OnPropertyChanged(nameof(IsPipelinesView));
            OnPropertyChanged(nameof(DetailEscHint));
            OnSelectionChanged(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// What Esc in the detail pane does, for the footer: the run pane's (back to the stages from an open job's log) in
    /// the Runs view; the default in the Pipelines view, whose pane has no deeper level.
    /// </summary>
    public string? DetailEscHint => IsPipelinesView ? null : Panel.Detail.EscHint;

    /// <summary>Whether the Runs view is shown.</summary>
    public bool IsRunsView => SelectedView.View == PipelinesPageView.Runs;

    /// <summary>Whether the Pipelines view is shown.</summary>
    public bool IsPipelinesView => SelectedView.View == PipelinesPageView.Pipelines;

    public ProjectPipelineRunPanel Panel { get; }

    public PipelineRunFilterBar Filters { get; }

    /// <summary>The scope switcher's choices: Everyone, Mine.</summary>
    public IReadOnlyList<PipelineRunScopeOption> ScopeOptions { get; } =
    [
        new(PipelineRunScope.Everyone, ProjectPipelineRunRules.ScopeName(PipelineRunScope.Everyone)),
        new(PipelineRunScope.Mine, ProjectPipelineRunRules.ScopeName(PipelineRunScope.Mine)),
    ];

    /// <summary>The scope shown; a change is saved in settings, so the page starts on it next time.</summary>
    public PipelineRunScopeOption SelectedScope
    {
        get;
        set
        {
            if (value is null || !SetProperty(ref field, value))
            {
                return;
            }

            Panel.Scope = value.Scope;
            if (_settings.Current.PipelineRunOptions.Scope != value.Scope)
            {
                _settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { Scope = value.Scope } });
            }
        }
    }

    /// <summary>The window picker's choices: the last 7, 30 or 90 days.</summary>
    public IReadOnlyList<PipelineRunWindowOption> WindowOptions { get; } =
        [.. PipelineRunSettings.Windows.Select(d => new PipelineRunWindowOption(d, ProjectPipelineRunRules.WindowShortName(d)))];

    /// <summary>The window shown; a change is saved in settings and reads again.</summary>
    public PipelineRunWindowOption SelectedWindow
    {
        get;
        set
        {
            if (value is null || !SetProperty(ref field, value))
            {
                return;
            }

            Panel.SetWindow(value.Days);
        }
    }

    /// <summary>Which pane has the focus: the list or the detail pane (the window's).</summary>
    public PaneFocus Panes { get; }

    /// <summary>What the keys act on: the selected run (<c>web Deploy 20261214.1</c>) or pipeline, or null.</summary>
    public string? SubjectName => IsPipelinesView ? PipelineList.Detail.Selected?.SubjectName : Panel.Detail.Selected?.Name;

    /// <summary>The selected run, for the side pane's selection tab in a narrow window (a pipeline is not an item: none).</summary>
    public IPaneSubject? Subject => IsPipelinesView ? null : Panel.Detail.Selected;

    public void ClaimSelection() => Panel.Detail.Selection.Claim();

    /// <summary>The selection's detail pane, whose commands the palette lists.</summary>
    public object? SubjectContent => IsPipelinesView
        ? (PipelineList.Detail.HasSelection ? PipelineList.Detail : null)
        : (Panel.Detail.Selected is null ? null : Panel.Detail);

    /// <summary>The pane's links: the run's jobs or the open job's steps, or the pipeline's recent runs.</summary>
    public IPaneLinks? Links => IsPipelinesView
        ? (PipelineList.Detail.HasSelection ? PipelineList.Detail.Links : null)
        : (Panel.Detail.HasSelection ? Panel.Detail.Links : null);

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    PipelineRunPanel? IPipelineRunPage.PipelineRuns => null;

    /// <summary>Moves the selection by <paramref name="delta"/> rows across the groups; returns the new row.</summary>
    public object? MoveSelection(int delta) => IsPipelinesView ? PipelineList.MoveSelection(delta) : Panel.MoveSelection(delta);

    /// <inheritdoc />
    public bool Lists(ItemRef item) => IsRunsView && Panel.VisibleRows().Any(r => ((IPaneSubject)r).Ref == item);

    /// <inheritdoc />
    public bool SelectItem(ItemRef item) => IsRunsView && Panel.StartAction(ProjectPipelineRunPanel.SelectRunAction + item.Id);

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
        if (IsPipelinesView)
        {
            PipelineList.Refresh();
        }
        else
        {
            Panel.Refresh();
        }
    }

    public Task WhenLoadedAsync() => IsPipelinesView ? PipelineList.WhenLoadedAsync() : Panel.WhenLoadedAsync();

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

        if (IsPipelinesView)
        {
            if (name.StartsWith(FilterActionPrefix, StringComparison.OrdinalIgnoreCase)
                && name[FilterActionPrefix.Length..] is var filter && filter.StartsWith("text=", StringComparison.OrdinalIgnoreCase))
            {
                PipelineList.Filter = filter["text=".Length..];
                return true;
            }

            if (string.Equals(name, ClearFiltersAction, StringComparison.OrdinalIgnoreCase))
            {
                PipelineList.Filter = string.Empty;
                return true;
            }

            return PipelineList.StartAction(name);
        }

        if (name.StartsWith(FilterActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!PipelineRunFilterRules.TryApply(name[FilterActionPrefix.Length..], Panel.Filter, out var filter))
            {
                return false;
            }

            Panel.Filter = filter;
            return true;
        }

        switch (name.ToLowerInvariant())
        {
            case ClearFiltersAction:
                Filters.Clear();
                return true;
            case ShowFiltersAction:
                Filters.IsExpanded = true;
                return true;
            default:
                return Panel.StartAction(name);
        }
    }

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        PipelineList.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        PipelineList.Detail.Selection.SelectedRowChanged -= OnSelectedPipelineChanged;
        Panel.Detail.PropertyChanged -= OnRunDetailChanged;
        PipelineList.Dispose();
        Panel.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        Panel.PropertyChanged -= OnPanelChanged;
        Filters.Dispose();
        Panel.Dispose();
    }

    // The scope changed by an action or the palette: the switcher follows (and saves it).
    private void OnPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectPipelineRunPanel.Scope) && SelectedScope.Scope != Panel.Scope)
        {
            SelectedScope = ScopeOf(Panel.Scope);
        }

        if (e.PropertyName == nameof(ProjectPipelineRunPanel.WindowDays) && SelectedWindow.Days != Panel.WindowDays)
        {
            SelectedWindow = WindowOptions.First(o => o.Days == Panel.WindowDays);
        }
    }

    // The scope option for a saved scope; one the app does not offer is Everyone's.
    private PipelineRunScopeOption ScopeOf(PipelineRunScope scope) => ScopeOptions.FirstOrDefault(o => o.Scope == scope) ?? ScopeOptions[0];

    // The selected pipeline renamed (or otherwise changed) by a refresh: the footer's subject follows.
    private void OnSelectedPipelineChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PipelineRowViewModel.SubjectName) or nameof(PipelineRowViewModel.Name) && IsPipelinesView)
        {
            OnPropertyChanged(nameof(SubjectName));
        }
    }

    private void OnRunDetailChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PipelineRunDetailViewModel.EscHint))
        {
            OnPropertyChanged(nameof(DetailEscHint));
        }
    }

    // Only the shown view's list is read (and polled).
    private void ShowView()
    {
        if (PipelineList is null)
        {
            return;
        }

        Panel.IsPageVisible = _isShown && IsRunsView;
        PipelineList.IsPageVisible = _isShown && IsPipelinesView;
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Links));
        OnPropertyChanged(nameof(SubjectContent));
        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(Subject));

        // Nothing left to show (a filter hid every row, or j/k stopped on a "Show more" row): the keys go back to the list.
        var hasSelection = IsPipelinesView ? PipelineList.Detail.HasSelection : Panel.Detail.HasSelection;
        if (_isShown && !hasSelection && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }
}
