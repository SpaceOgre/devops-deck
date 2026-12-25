using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Access;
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
/// <param name="View">Runs, Pipelines or Library.</param>
/// <param name="Name">How its tab shows it.</param>
public sealed record PipelinesViewOption(PipelinesPageView View, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Pipelines page, in one of three views chosen by the tabs above the list (remembered in settings): Runs, the
/// project's recent runs (Everyone, or Mine) with the filter bar above the list and the selected run's detail pane on the
/// right, the same pane and actions as on home; or Pipelines
/// (<see cref="PipelineListPanel"/>), one row per pipeline by folder with its latest run, and the selected pipeline's pane;
/// or Library (<see cref="LibraryPanel"/>), the project's variable groups, left out when Azure DevOps refuses them.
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

    /// <summary><c>--action view:runs</c>, <c>view:pipelines</c> or <c>view:library</c>: shows that view.</summary>
    public const string ViewAction = "view:";

    private readonly SettingsStore _settings;

    // Whether a view chosen is the one to open next time: not while the page is made, and not one shown because the other went.
    private bool _isSaving;
    private readonly ProjectKey _project;
    private bool _isShown;
    private string? _notice;

    /// <param name="connection">The connection whose runs it shows.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    public PipelinesViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connection);
        _settings = services.Settings;
        _project = connection.Key;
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
        Library = new LibraryPanel(connection, services, Panes);
        Library.Detail.Selection.SelectionChanged += OnSelectionChanged;
        Library.Detail.Selection.SelectedRowChanged += OnSelectedGroupChanged;
        var hasLibrary = !PipelinesFeature.IsLibraryLeftOut(_settings.Current, _project);
        (ViewOptions, Views) = ViewsOf(hasLibrary);
        _settings.Changed += OnSettingsChanged;
        PipelineList.Detail.Selection.SelectionChanged += OnSelectionChanged;
        PipelineList.Detail.Selection.SelectedRowChanged += OnSelectedPipelineChanged;
        Panel.Detail.PropertyChanged += OnRunDetailChanged;

        // A saved value the app does not offer (a hand-edited or newer file, the Library while it is left out) opens the Runs
        // view. It stays saved, so the Library is shown again when it is back.
        var saved = _settings.Current.PipelineRunOptions.View;
        SelectedView = ViewOptions.FirstOrDefault(o => o.View == saved) ?? ViewOptions[0];
        _isSaving = true;
        _notice = saved == PipelinesPageView.Library && !hasLibrary ? LibraryLeftOutNotice : null;
    }

    /// <summary>The views as the toolbar's tabs and Ctrl+1 to Ctrl+3 choose them.</summary>
    public PageViews Views { get; private set => SetProperty(ref field, value); }

    /// <summary>The Pipelines view's list and pane.</summary>
    public PipelineListPanel PipelineList { get; }

    /// <summary>What the footer says when the Library was shown last and is left out now.</summary>
    public const string LibraryLeftOutNotice = "The Library is left out: Azure DevOps refused to show the variable groups. Settings › Pages says more.";

    /// <summary>The Library view's list and pane.</summary>
    public LibraryPanel Library { get; }

    /// <summary>The page's views: Runs, Pipelines, and Library unless it is left out. The tab goes and comes in place.</summary>
    public IReadOnlyList<PipelinesViewOption> ViewOptions { get; private set => SetProperty(ref field, value); }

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
            if (_isSaving && _settings.Current.PipelineRunOptions.View != value.View)
            {
                _settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { View = value.View } });
            }

            ShowView();
            OnPropertyChanged(nameof(IsRunsView));
            OnPropertyChanged(nameof(IsPipelinesView));
            OnPropertyChanged(nameof(IsLibraryView));
            OnPropertyChanged(nameof(LinkWords));
            OnPropertyChanged(nameof(DetailEscHint));
            OnSelectionChanged(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// What Esc in the detail pane does, for the footer: the run pane's (back to the stages from an open job's log) in
    /// the Runs view; the default in the others, whose panes have no deeper level.
    /// </summary>
    public string? DetailEscHint => IsRunsView ? Panel.Detail.EscHint : null;

    /// <summary>What the footer says of the Library's variables, which are no links; null in the other views.</summary>
    public PaneLinkWords? LinkWords => IsLibraryView ? _variables : null;

    private static readonly PaneLinkWords _variables = new("variables", "copy value");

    /// <summary>Whether the Runs view is shown.</summary>
    public bool IsRunsView => SelectedView.View == PipelinesPageView.Runs;

    /// <summary>Whether the Pipelines view is shown.</summary>
    public bool IsPipelinesView => SelectedView.View == PipelinesPageView.Pipelines;

    /// <summary>Whether the Library is shown.</summary>
    public bool IsLibraryView => SelectedView.View == PipelinesPageView.Library;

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

    /// <inheritdoc />
    public ProjectSwitch? Projects => Panes.Projects;

    /// <summary>What the keys act on: the selected run (<c>web Deploy 20261214.1</c>), pipeline or variable group, or null.</summary>
#pragma warning disable CS8524 // Every view is named: a new one has to be placed here.
    public string? SubjectName => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => PipelineList.Detail.Selected?.SubjectName,
        PipelinesPageView.Library => Library.Detail.Selected?.SubjectName,
        PipelinesPageView.Runs => Panel.Detail.Selected?.Name,
    };
#pragma warning restore CS8524

    /// <summary>The selected run, for the side pane's selection tab in a narrow window (a pipeline or a variable group is not an item: none).</summary>
    public IPaneSubject? Subject => IsRunsView ? Panel.Detail.Selected : null;

    public void ClaimSelection()
    {
        if (IsLibraryView)
        {
            Library.Detail.Selection.Claim();
        }
        else
        {
            Panel.Detail.Selection.Claim();
        }
    }

    /// <summary>The selection's detail pane, whose commands the palette lists.</summary>
#pragma warning disable CS8524 // Every view is named: a new one has to be placed here.
    public object? SubjectContent => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => PipelineList.Detail.HasSelection ? PipelineList.Detail : null,
        PipelinesPageView.Library => Library.Detail.HasSelection ? Library.Detail : null,
        PipelinesPageView.Runs => Panel.Detail.Selected is null ? null : Panel.Detail,
    };
#pragma warning restore CS8524

    /// <summary>The pane's links: the run's jobs or the open job's steps, the pipeline's recent runs, or the group's variables.</summary>
#pragma warning disable CS8524 // Every view is named: a new one has to be placed here.
    public IPaneLinks? Links => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => PipelineList.Detail.HasSelection ? PipelineList.Detail.Links : null,
        PipelinesPageView.Library => Library.Detail.HasSelection ? Library.Detail.Links : null,
        PipelinesPageView.Runs => Panel.Detail.HasSelection ? Panel.Detail.Links : null,
    };
#pragma warning restore CS8524

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    PipelineRunPanel? IPipelineRunPage.PipelineRuns => null;

    /// <summary>Moves the selection by <paramref name="delta"/> rows across the groups; returns the new row.</summary>
#pragma warning disable CS8524 // Every view is named: a new one has to be placed here.
    public object? MoveSelection(int delta) => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => PipelineList.MoveSelection(delta),
        PipelinesPageView.Library => Library.MoveSelection(delta),
        PipelinesPageView.Runs => Panel.MoveSelection(delta),
    };
#pragma warning restore CS8524

    /// <inheritdoc />
    public bool Lists(ItemRef item) => IsRunsView && Panel.VisibleRows().Any(r => ((IPaneSubject)r).Ref == item);

    /// <inheritdoc />
    public bool SelectItem(ItemRef item) => IsRunsView && Panel.StartAction(ProjectPipelineRunPanel.SelectRunAction + item.Id);

    /// <inheritdoc />
    public void OnShowing()
    {
        // The Library may be left out in this project only: the view stays then.
        var saved = _settings.Current.PipelineRunOptions;
        SelectedView = ViewOptions.FirstOrDefault(o => o.View == saved.View) ?? SelectedView;
        SelectedScope = ScopeOf(saved.Scope);
        SelectedWindow = WindowOptions.FirstOrDefault(o => o.Days == saved.WindowDays) ?? SelectedWindow;
    }

    public void OnShown()
    {
        _isShown = true;
        ShowView();
        if (_notice is not null)
        {
            (Panes.Notice, _notice) = (_notice, null);
        }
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
        else if (IsLibraryView)
        {
            Library.Refresh();
        }
        else
        {
            Panel.Refresh();
        }
    }

#pragma warning disable CS8524 // Every view is named: a new one has to be placed here.
    public Task WhenLoadedAsync() => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => PipelineList.WhenLoadedAsync(),
        PipelinesPageView.Library => Library.WhenLoadedAsync(),
        PipelinesPageView.Runs => Panel.WhenLoadedAsync(),
    };
#pragma warning restore CS8524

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

        if (!IsRunsView)
        {
            if (name.StartsWith(FilterActionPrefix, StringComparison.OrdinalIgnoreCase)
                && name[FilterActionPrefix.Length..] is var filter && filter.StartsWith("text=", StringComparison.OrdinalIgnoreCase))
            {
                SetFilter(filter["text=".Length..]);
                return true;
            }

            if (string.Equals(name, ClearFiltersAction, StringComparison.OrdinalIgnoreCase))
            {
                SetFilter(string.Empty);
                return true;
            }

            return IsLibraryView ? Library.StartAction(name) : PipelineList.StartAction(name);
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

    // The filter box of the Pipelines view or the Library.
    private void SetFilter(string text)
    {
        if (IsLibraryView)
        {
            Library.Filter = text;
        }
        else
        {
            PipelineList.Filter = text;
        }
    }

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        PipelineList.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        PipelineList.Detail.Selection.SelectedRowChanged -= OnSelectedPipelineChanged;
        Panel.Detail.PropertyChanged -= OnRunDetailChanged;
        PipelineList.Dispose();
        Library.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        Library.Detail.Selection.SelectedRowChanged -= OnSelectedGroupChanged;
        Library.Dispose();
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

    private void OnSelectedGroupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryRowViewModel.Name) && IsLibraryView)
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

    private (IReadOnlyList<PipelinesViewOption> Options, PageViews Views) ViewsOf(bool hasLibrary)
    {
        IReadOnlyList<PipelinesViewOption> options =
        [
            new(PipelinesPageView.Runs, "Runs"),
            new(PipelinesPageView.Pipelines, "Pipelines"),
            .. hasLibrary ? [new PipelinesViewOption(PipelinesPageView.Library, "Library")] : Array.Empty<PipelinesViewOption>(),
        ];
        return (options, new PageViews(Panes, i => SelectedView = options[i], [.. options.Select(o => o.Name)]));
    }

    // The Library was refused, or may be read again. Only its tab goes or comes: a refusal may be known only when the person has
    // gone on to a run, whose log and selection stay.
    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        var hasLibrary = !PipelinesFeature.IsLibraryLeftOut(settings, _project);
        if (hasLibrary == ViewOptions.Any(o => o.View == PipelinesPageView.Library))
        {
            return;
        }

        var wasShown = IsLibraryView;
        (ViewOptions, Views) = ViewsOf(hasLibrary);
        if (!hasLibrary)
        {
            if (wasShown)
            {
                LeaveLibrary();
            }

            Library.Forget();
        }
        else if (!_isShown && settings.PipelineRunOptions.View == PipelinesPageView.Library)
        {
            // It was shown last, and nobody looks at the page: it opens on it again.
            _notice = null;
            SelectedView = ViewOptions[^1];
        }

        Views.Select(ViewOptions.TakeWhile(o => o != SelectedView).Count());
    }

    // The choice of the Library stays saved, so it opens again when it is back.
    private void LeaveLibrary()
    {
        _isSaving = false;
        SelectedView = ViewOptions[0];
        _isSaving = true;
        if (!_isShown)
        {
            _notice = LibraryLeftOutNotice;
            return;
        }

        if (Panes.Focused == Pane.List || (Panes.IsDetailFocused && !Panes.IsItemInMain))
        {
            Panes.FocusRows(withoutRing: true);
        }

        Panes.Notice = LibraryLeftOutNotice;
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
        Library.IsPageVisible = _isShown && IsLibraryView;
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Links));
        OnPropertyChanged(nameof(SubjectContent));
        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(Subject));

        // Nothing left to show (a filter hid every row, or j/k stopped on a "Show more" row): the keys go back to the list.
        var hasSelection = SubjectContent is not null;
        if (_isShown && !hasSelection && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }
}
