using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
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
/// list is read. With "All" chosen in its row of projects each view shows every project's (<see cref="OfAll"/>), each row in
/// its own project's panel.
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
    private readonly Func<AppSettings, bool> _hasLibrary;
    private readonly ProjectPanels<ProjectPipelineRunPanel> _runs;
    private ProjectPipelineRunPanel? _watchedRuns;
    private PipelineListPanel? _watchedPipelines;
    private LibraryPanel? _watchedLibrary;
    private bool _isShown;
    private string? _notice;
    private Task _findingPipeline = Task.CompletedTask;

    /// <param name="connection">The connection whose runs it shows.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    public PipelinesViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
        : this(
            services,
            panes ??= new PaneFocus(),
            new(RunsOf(connection, services, panes)),
            new(new PipelineListPanel(connection, services, panes.Opener)),
            new(new LibraryPanel(connection, services, panes)),
            settings => !PipelinesFeature.IsLibraryLeftOut(settings, connection.Key))
    {
    }

    private PipelinesViewModel(
        AppServices services,
        PaneFocus panes,
        ProjectPanels<ProjectPipelineRunPanel> runs,
        ProjectPanels<PipelineListPanel> pipelines,
        ProjectPanels<LibraryPanel> groups,
        Func<AppSettings, bool> hasLibraryIn)
    {
        _settings = services.Settings;
        _hasLibrary = hasLibraryIn;
        Panes = panes;
        _runs = runs;
        AllRuns = runs.IsOfAll ? new PipelineRunProjects(runs, services.Time) : null;
        Runs = AllRuns is { } all ? all : runs.Showing;
        Runs.PropertyChanged += OnRunsChanged;
        Filters = new PipelineRunFilterBar(Runs);
        ListPane = new ListPaneWidth(services.Settings);
        SelectedScope = ScopeOf(Runs.Scope);
        SelectedWindow = WindowOptions.First(o => o.Days == Runs.WindowDays);
        Catalog = new ProjectEntries<PipelineListPanel>(pipelines, "Pipelines", services.Time);
        VariableGroups = new ProjectEntries<LibraryPanel>(groups, "Variable groups", services.Time);
        var hasLibrary = _hasLibrary(_settings.Current);
        (ViewOptions, Views) = ViewsOf(hasLibrary);
        _settings.Changed += OnSettingsChanged;
        runs.SelectionChanged += OnSelectionChanged;
        pipelines.SelectionChanged += OnSelectionChanged;
        groups.SelectionChanged += OnSelectionChanged;
        runs.PropertyChanged += OnShowingChanged;
        pipelines.PropertyChanged += OnShowingChanged;
        groups.PropertyChanged += OnShowingChanged;
        WatchShowing();
        bool IsInPane() => _isShown && Panes.IsDetailFocused;
        (runs.IsInPane, pipelines.IsInPane, groups.IsInPane) = (IsInPane, IsInPane, IsInPane);

        // A saved value the app does not offer (a hand-edited or newer file, the Library while it is left out) opens the Runs
        // view. It stays saved, so the Library is shown again when it is back.
        var saved = _settings.Current.PipelineRunOptions.View;
        SelectedView = ViewOptions.FirstOrDefault(o => o.View == saved) ?? ViewOptions[0];
        _isSaving = true;
        _notice = saved == PipelinesPageView.Library && !hasLibrary ? LibraryLeftOutNotice : null;
    }

    /// <summary>The page over all projects.</summary>
    public static PipelinesViewModel OfAll(AppServices services, PaneFocus panes)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(panes);
        var (connections, settings) = (services.Connection, services.Settings);
        bool IsLeftOut(ActiveConnection project) => PipelinesFeature.IsLeftOut(settings.Current, project.Key);
        return new(
            services,
            panes,
            new(connections, settings, IsLeftOut, project =>
            {
                var panel = RunsOf(project, services, panes);
                panel.Detail.Selection.AutoSelect = false;
                return panel;
            })
            {
                TakeOver = (before, next) => next.Detail.JobLog.TakeOver(before.Detail.JobLog),
            },
            new(connections, settings, IsLeftOut, project =>
            {
                var panel = new PipelineListPanel(project, services, panes.Opener) { NamesProject = true };
                panel.Detail.Selection.AutoSelect = false;
                return panel;
            }),
            new(connections, settings, project => PipelinesFeature.IsLibraryLeftOut(settings.Current, project.Key), project =>
            {
                var panel = new LibraryPanel(project, services, panes) { NamesProject = true };
                panel.Detail.Selection.AutoSelect = false;
                return panel;
            }),
            now => connections.Projects.Any(p => !PipelinesFeature.IsLibraryLeftOut(now, p.Key)));
    }

    private static ProjectPipelineRunPanel RunsOf(ActiveConnection connection, AppServices services, PaneFocus panes)
    {
        ArgumentNullException.ThrowIfNull(services);
        var panel = new ProjectPipelineRunPanel(connection, services, services.Settings.Current.PipelineRunOptions.Scope, panes.Opener);
        panel.Detail.IsPaneFocused = () => panes.IsDetailFocused;
        return panel;
    }

    /// <summary>The views as the toolbar's tabs and Ctrl+1 to Ctrl+3 choose them.</summary>
    public PageViews Views { get; private set => SetProperty(ref field, value); }

    /// <summary>The Pipelines view's list, of the page's project or of all.</summary>
    public ProjectEntries<PipelineListPanel> Catalog { get; }

    /// <summary>The Library view's list, of the page's project or of all.</summary>
    public ProjectEntries<LibraryPanel> VariableGroups { get; }

    /// <summary>The project's pipelines; over all projects those of the selected one, whose pane the page shows.</summary>
    public PipelineListPanel PipelineList => Catalog.Panels.Showing;

    /// <summary>What the footer says when the Library was shown last and is left out now.</summary>
    public const string LibraryLeftOutNotice = "The Library is left out: Azure DevOps refused to show the variable groups. Settings › Pages says more.";

    /// <summary>The project's variable groups; over all projects those of the selected one, whose pane the page shows.</summary>
    public LibraryPanel Library => VariableGroups.Panels.Showing;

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

    /// <summary>What the Runs view's switchers and filters work on.</summary>
    public IPipelineRunList Runs { get; }

    /// <summary>All projects' runs while the page shows them together, else null.</summary>
    public PipelineRunProjects? AllRuns { get; }

    /// <summary>The runs while the page shows one project's, else null.</summary>
    public ProjectPipelineRunPanel? OneProjectRuns => AllRuns is null ? Panel : null;

    /// <summary>The project's runs; over all projects those of the selected run, whose detail pane the page shows.</summary>
    public ProjectPipelineRunPanel Panel => _runs.Showing;

    /// <summary>The projects' runs, one for each project shown.</summary>
    public IReadOnlyList<ProjectPipelineRunPanel> Panels => _runs.All;

    /// <summary>Whether the page shows all projects.</summary>
    public bool IsOfAll => AllRuns is not null;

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

            Runs.Scope = value.Scope;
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

            Runs.SetWindow(value.Days);
        }
    }

    /// <summary>Which pane has the focus: the list or the detail pane (the window's).</summary>
    public PaneFocus Panes { get; }

    /// <inheritdoc />
    public ProjectSwitch? Projects => Panes.Projects;

    /// <summary>What the keys act on: the selected run (<c>web Deploy 20261214.1</c>), pipeline or variable group, or null.</summary>
    public string? SubjectName => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => PipelineList.Detail.Selected?.SubjectName,
        PipelinesPageView.Library => Library.Detail.Selected?.SubjectName,
        PipelinesPageView.Runs => Panel.Detail.Selected?.Name,
    };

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
    public object? SubjectContent => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => PipelineList.Detail.HasSelection ? PipelineList.Detail : null,
        PipelinesPageView.Library => Library.Detail.HasSelection ? Library.Detail : null,
        PipelinesPageView.Runs => Panel.Detail.Selected is null ? null : Panel.Detail,
    };

    /// <summary>The pane's links: the run's jobs or the open job's steps, the pipeline's recent runs, or the group's variables.</summary>
    public IPaneLinks? Links => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => PipelineList.Detail.HasSelection ? PipelineList.Detail.Links : null,
        PipelinesPageView.Library => Library.Detail.HasSelection ? Library.Detail.Links : null,
        PipelinesPageView.Runs => Panel.Detail.HasSelection ? Panel.Detail.Links : null,
    };

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    PipelineRunPanel? IPipelineRunPage.PipelineRuns => null;

    /// <summary>Moves the selection by <paramref name="delta"/> rows across the groups; returns the new row.</summary>
    public object? MoveSelection(int delta) => SelectedView.View switch
    {
        PipelinesPageView.Pipelines => Catalog.Move(delta),
        PipelinesPageView.Library => VariableGroups.Move(delta),
        PipelinesPageView.Runs => AllRuns is { } all ? all.Groups.Move(delta) : Panel.MoveSelection(delta),
    };

    /// <inheritdoc />
    public bool Lists(ItemRef item) => IsRunsView && With(item) is not null;

    /// <inheritdoc />
    public bool SelectItem(ItemRef item) => IsRunsView && (With(item) ?? Panel).StartAction(ProjectPipelineRunPanel.SelectRunAction + item.Id);

    // The item says which project it is of.
    private ProjectPipelineRunPanel? With(ItemRef item) => _runs.All.FirstOrDefault(p => p.VisibleRows().Any(r => ((IPaneSubject)r).Ref == item));

    /// <inheritdoc />
    public void OnShowing()
    {
        // The Library may be left out in this project only: the view stays then.
        var saved = _settings.Current.PipelineRunOptions;
        SelectedView = ViewOptions.FirstOrDefault(o => o.View == saved.View) ?? SelectedView;
        SelectedScope = ScopeOf(saved.Scope);
        SelectedWindow = WindowOptions.FirstOrDefault(o => o.Days == saved.WindowDays) ?? SelectedWindow;
        foreach (var panel in _runs.All)
        {
            panel.Detail.JobLog.UpdateColumn();
        }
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
            Catalog.Panels.Refresh();
        }
        else if (IsLibraryView)
        {
            VariableGroups.Panels.Refresh();
        }
        else
        {
            _runs.Refresh();
        }
    }

    public async Task WhenLoadedAsync()
    {
        await _findingPipeline;
        await (SelectedView.View switch
        {
            PipelinesPageView.Pipelines => Catalog.Panels.WhenLoadedAsync(),
            PipelinesPageView.Library => VariableGroups.Panels.WhenLoadedAsync(),
            PipelinesPageView.Runs => _runs.WhenLoadedAsync(),
        });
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

            return IsLibraryView
                ? name.StartsWith(LibraryPanel.SelectAction, StringComparison.OrdinalIgnoreCase) ? VariableGroups.Panels.All.Any(p => p.StartAction(name)) : Library.StartAction(name)
                : name.StartsWith(PipelineListPanel.SelectAction, StringComparison.OrdinalIgnoreCase) ? Catalog.Panels.All.Any(p => p.StartAction(name))
                : name.StartsWith(ProjectPipelineRunPanel.RunPipelineAction, StringComparison.OrdinalIgnoreCase) ? RunNew(name, Catalog.Panels, p => p.ReadPipelinesAsync(), (p, id) => p.Knows(id), p => p.StartAction(name))
                : PipelineList.StartAction(name);
        }

        if (name.StartsWith(FilterActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!PipelineRunFilterRules.TryApply(name[FilterActionPrefix.Length..], Runs.Filter, out var filter))
            {
                return false;
            }

            Runs.Filter = filter;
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
        }

        return AllRuns is { } all ? StartOverAll(all, name) : Panel.StartAction(name);
    }

    // What the Runs view does as a whole is done in every project, a row is chosen in the first that has it, and anything
    // else is done to the selected run, in its own.
    private bool StartOverAll(PipelineRunProjects all, string name)
    {
        if (PipelineRunListRules.Switch(all, name) is { } isSwitched)
        {
            return isSwitched;
        }

        if (PipelineRunListRules.IsSelectAction(name))
        {
            return _runs.All.Any(p => p.StartAction(name));
        }

        if (name.StartsWith(ProjectPipelineRunPanel.RunPipelineAction, StringComparison.OrdinalIgnoreCase))
        {
            return RunNew(name, _runs, p => p.ReadPipelinesAsync(), (p, id) => p.Knows(id), p => p.StartAction(name));
        }

        switch (name.ToLowerInvariant())
        {
            case ProjectPipelineRunPanel.ShowAllPipelinesAction when all.HasHidden:
                all.ShowAllPipelines();
                return true;
            case ProjectPipelineRunPanel.PickPipelinesAction:
                all.IsPickerOpen = true;
                return true;
            case ProjectPipelineRunPanel.ShowMoreAction:
                return _runs.All.Any(p => p.StartAction(name));
            default:
                return Panel.StartAction(name);
        }
    }

    // Run new begins without a row: in the one project that has such a pipeline, once the pipelines of all are known. In more
    // than one, or none, it is not started and the footer says why, never in the first or in the one that answered first.
    private bool RunNew<TPanel>(string name, ProjectPanels<TPanel> panels, Func<TPanel, Task<bool>> read, Func<TPanel, string, bool> knows, Func<TPanel, bool> start)
        where TPanel : class, IProjectPanel
    {
        if (panels.All is [var only])
        {
            return start(only);
        }

        _findingPipeline = FindAsync(panels.All, name[ProjectPipelineRunPanel.RunPipelineAction.Length..]);
        return true;

        async Task FindAsync(IReadOnlyList<TPanel> all, string id)
        {
            var isRead = await Task.WhenAll(all.Select(read));
            if (!_isShown || !ReferenceEquals(all, panels.All))
            {
                return;
            }

            List<TPanel> with = [.. all.Where(p => knows(p, id))];
            List<string> unknown = [.. all.Where((_, i) => !isRead[i]).Select(p => p.Connection.Project)];
            var notice = (with, unknown) switch
            {
                (_, [_, ..]) => $"The pipelines of {WordText.Join(unknown)} are not known, so nothing was started: choose the project first, Alt with its number.",
                ([], _) => "None of your projects lists that pipeline.",
                ([var one], _) => start(one) ? null : "That pipeline is not shown in its project, so nothing was started.",
                _ => "Several of your projects have that pipeline: choose the project first, Alt with its number.",
            };
            Panes.Notice = notice ?? Panes.Notice;
        }
    }

    // The filter box of the Pipelines view or the Library.
    private void SetFilter(string text)
    {
        if (IsLibraryView)
        {
            VariableGroups.Filter = text;
        }
        else
        {
            Catalog.Filter = text;
        }
    }

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        foreach (var panels in new INotifyPropertyChanged[] { _runs, Catalog.Panels, VariableGroups.Panels })
        {
            panels.PropertyChanged -= OnShowingChanged;
        }

        _runs.SelectionChanged -= OnSelectionChanged;
        Catalog.Panels.SelectionChanged -= OnSelectionChanged;
        VariableGroups.Panels.SelectionChanged -= OnSelectionChanged;
        Unwatch();
        Catalog.Dispose();
        VariableGroups.Dispose();
        Runs.PropertyChanged -= OnRunsChanged;
        Filters.Dispose();
        AllRuns?.Dispose();
        _runs.Dispose();
    }

    // Another project's row was selected: its panel is the page's from now on.
    private void OnShowingChanged(object? sender, PropertyChangedEventArgs e)
    {
        WatchShowing();
        OnPropertyChanged(ReferenceEquals(sender, _runs) ? nameof(Panel) : ReferenceEquals(sender, Catalog.Panels) ? nameof(PipelineList) : nameof(Library));
        OnPropertyChanged(nameof(DetailEscHint));
    }

    private void WatchShowing()
    {
        Unwatch();
        (_watchedRuns, _watchedPipelines, _watchedLibrary) = (Panel, PipelineList, Library);
        _watchedRuns.Detail.PropertyChanged += OnRunDetailChanged;
        _watchedPipelines.Detail.Selection.SelectedRowChanged += OnSelectedPipelineChanged;
        _watchedLibrary.Detail.Selection.SelectedRowChanged += OnSelectedGroupChanged;
    }

    private void Unwatch()
    {
        _watchedRuns?.Detail.PropertyChanged -= OnRunDetailChanged;
        _watchedPipelines?.Detail.Selection.SelectedRowChanged -= OnSelectedPipelineChanged;
        _watchedLibrary?.Detail.Selection.SelectedRowChanged -= OnSelectedGroupChanged;
    }

    // The scope changed by an action or the palette: the switcher follows (and saves it).
    private void OnRunsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IPipelineRunList.Scope) && SelectedScope.Scope != Runs.Scope)
        {
            SelectedScope = ScopeOf(Runs.Scope);
        }

        if (e.PropertyName == nameof(IPipelineRunList.WindowDays) && SelectedWindow.Days != Runs.WindowDays)
        {
            SelectedWindow = WindowOptions.First(o => o.Days == Runs.WindowDays);
        }
    }

    // The scope option for a saved scope; one the app does not offer is Everyone's.
    private PipelineRunScopeOption ScopeOf(PipelineRunScope scope) => ScopeOptions.FirstOrDefault(o => o.Scope == scope) ?? ScopeOptions[0];

    // The selected pipeline renamed (or otherwise changed) by a refresh: the footer's subject follows.
    private void OnSelectedPipelineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PipelineRowViewModel.SubjectName) or nameof(PipelineRowViewModel.Name) && IsPipelinesView)
        {
            OnPropertyChanged(nameof(SubjectName));
        }
    }

    private void OnSelectedGroupChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryRowViewModel.Name) && IsLibraryView)
        {
            OnPropertyChanged(nameof(SubjectName));
        }
    }

    private void OnRunDetailChanged(object? sender, PropertyChangedEventArgs e)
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
        var hasLibrary = _hasLibrary(settings);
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
        if (Catalog is null)
        {
            return;
        }

        _runs.IsPageVisible = _isShown && IsRunsView;
        Catalog.Panels.IsPageVisible = _isShown && IsPipelinesView;
        VariableGroups.Panels.IsPageVisible = _isShown && IsLibraryView;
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
