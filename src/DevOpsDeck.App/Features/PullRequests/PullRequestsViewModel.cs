using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The Pull requests page: the view switcher (Mine, All active, saved views) and the filter bar above the list, with
/// the detail pane of the selected pull request on the right. Mine is "Needs my review", "Created by me" and a
/// collapsed "Other" (drafts and pull requests I already voted on); All active is every active pull request of the
/// project, newest first. With "All" chosen in its row of projects it shows every project's together
/// (<see cref="OfAll"/>), each row in its own project's panel.
/// </summary>
public sealed class PullRequestsViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IPullRequestPage, IMeasuredRefresh, IPanePage, IItemListPage, IDisposable
{
    /// <summary><c>--action view:&lt;name&gt;</c> shows a view (Mine, All active or a saved one).</summary>
    public const string ViewActionPrefix = "view:";

    /// <summary><c>--action filter:&lt;field&gt;=&lt;value&gt;</c> sets a filter (an empty value removes it).</summary>
    public const string FilterActionPrefix = "filter:";

    /// <summary><c>--action save-view[:name]</c> opens the save dialog (with the name typed).</summary>
    public const string SaveViewAction = "save-view";

    public const string RenameViewAction = "rename-view";

    public const string DeleteViewAction = "delete-view";

    /// <summary>Confirms the open view dialog, as its primary button does.</summary>
    public const string ConfirmViewDialogAction = "confirm-view-dialog";

    public const string ClearFiltersAction = "clear-filters";

    /// <summary>Shows the filter pickers (for a screenshot).</summary>
    public const string ShowFiltersAction = "show-filters";

    private readonly ProjectPanels<PullRequestPanel> _panels;
    private bool _isShown;

    /// <param name="connection">The connection whose pull requests it shows.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    public PullRequestsViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
        : this(services, panes ??= new PaneFocus(), new ProjectPanels<PullRequestPanel>(new PullRequestPanel(connection, services, showOther: true, panes.Opener)))
    {
    }

    private PullRequestsViewModel(AppServices services, PaneFocus panes, ProjectPanels<PullRequestPanel> panels)
    {
        ArgumentNullException.ThrowIfNull(services);
        Panes = panes;
        _panels = panels;
        _panels.SelectionChanged += OnSelectionChanged;
        _panels.PropertyChanged += OnPanelsChanged;
        _panels.IsInPane = () => _isShown && Panes.IsDetailFocused;
        All = panels.IsOfAll ? new PullRequestProjects(panels, services.Time) : null;
        List = All is { } all ? all : panels.Showing;
        Filters = new PullRequestFilterBar(List);
        Views = new PullRequestViews(List, services.Settings);
        ListPane = new ListPaneWidth(services.Settings);
    }

    /// <summary>The page over all projects.</summary>
    public static PullRequestsViewModel OfAll(AppServices services, PaneFocus panes)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(panes);
        return new(services, panes, new ProjectPanels<PullRequestPanel>(
            services.Connection,
            services.Settings,
            project => PullRequestsFeature.IsLeftOut(services.Settings.Current, project.Key),
            project => new PullRequestPanel(project, services, showOther: true, panes.Opener) { AutoSelect = false })
        {
            TakeOver = (before, next) => PaneChoices.TakeOver(before.Detail, next.Detail),
        });
    }

    /// <summary>All projects' pull requests while the page shows them together, else null.</summary>
    public PullRequestProjects? All { get; }

    /// <summary>The page while it shows one project's, else null.</summary>
    public PullRequestPanel? OneProject => All is null ? Panel : null;

    /// <summary>What the views, the filters and the toolbar work on.</summary>
    public IPullRequestList List { get; }

    /// <summary>The project's panel; over all projects that of the selected row, whose detail pane the page shows.</summary>
    public PullRequestPanel Panel => _panels.Showing;

    /// <summary>Which pane has the focus: the list or the detail pane (the window's).</summary>
    public PaneFocus Panes { get; }

    /// <inheritdoc />
    public ProjectSwitch? Projects => Panes.Projects;

    /// <summary>What the keys act on: the selected pull request (<c>!4821</c>), or null.</summary>
    public string? SubjectName => Panel.Detail.Selected?.IdText;

    /// <summary>The selected row, for the side pane's selection tab in a narrow window.</summary>
    public IPaneSubject? Subject => Panel.Detail.Selected;

    public void ClaimSelection() => Panel.Detail.Selection.Claim();

    /// <summary>The selection's detail pane, whose commands the palette lists.</summary>
    public object? SubjectContent => Panel.Detail.HasSelection ? Panel.Detail : null;

    /// <summary>The detail pane's links: the linked work items on Overview.</summary>
    public IPaneLinks? Links => Panel.Detail.PaneLinks;

    /// <summary>Moves the selection by <paramref name="delta"/> rows across the groups; returns the new row.</summary>
    public object? MoveSelection(int delta) => All is { } all ? all.Groups.Move(delta) : Panel.Detail.MoveSelection(delta);

    /// <inheritdoc />
    public bool Lists(ItemRef item) => With(item) is not null;

    /// <inheritdoc />
    public bool SelectItem(ItemRef item) => (With(item) ?? Panel).StartAction(PullRequestPanel.SelectPullRequestAction + item.Id);

    // Two projects may have a pull request of the same number: the item says which.
    private PullRequestPanel? With(ItemRef item) =>
        _panels.All.FirstOrDefault(p => p.VisibleRows().Concat(p.IsAllActive ? [] : p.Other).Any(r => ((IPaneSubject)r).Ref == item));

    /// <summary>The filter bar above the list.</summary>
    public PullRequestFilterBar Filters { get; }

    /// <summary>The view switcher and its save, rename and delete dialog.</summary>
    public PullRequestViews Views { get; }

    PullRequestPanel? IPullRequestPage.PullRequests => Panel;

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    /// <inheritdoc />
    public void OnShowing()
    {
        Views.FollowSettings();
        foreach (var panel in _panels.All)
        {
            panel.Detail.UpdateTreeColumn();
        }
    }

    public void OnShown()
    {
        _isShown = true;
        _panels.IsPageVisible = true;
    }

    public void OnHidden()
    {
        _isShown = false;
        _panels.IsPageVisible = false;
    }

    public void Refresh() => _panels.Refresh();

    public Task WhenLoadedAsync() => _panels.WhenLoadedAsync();

    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(ViewActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Views.Choose(name[ViewActionPrefix.Length..]);
        }

        if (name.StartsWith(FilterActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!PullRequestFilterRules.TryApply(name[FilterActionPrefix.Length..], List.Filter, out var filter))
            {
                return false;
            }

            List.Filter = filter;
            return true;
        }

        if (name.StartsWith(SaveViewAction, StringComparison.OrdinalIgnoreCase))
        {
            var rest = name[SaveViewAction.Length..];
            if (rest.Length > 0 && rest[0] != ':')
            {
                return false;
            }

            Views.Save(rest.Length > 1 ? rest[1..] : null);
            return true;
        }

        switch (name.ToLowerInvariant())
        {
            case RenameViewAction:
                return Run(Views.RenameCommand);
            case DeleteViewAction:
                return Run(Views.DeleteCommand);
            case ConfirmViewDialogAction:
                return Run(Views.ConfirmDialogCommand);
            case ClearFiltersAction:
                Filters.Clear();
                return true;
            case ShowFiltersAction:
                Filters.IsExpanded = true;
                return true;
            default:
                // A row is chosen in the first project that has it; anything else is done to the selected one, in its own.
                return PullRequestPanel.IsSelectAction(name) ? _panels.All.Any(p => p.StartAction(name)) : Panel.StartAction(name);
        }
    }

    public Task RefreshAndWaitAsync() => Task.WhenAll(_panels.All.Select(p => p.RefreshAndWaitAsync()));

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter by title or id").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _panels.SelectionChanged -= OnSelectionChanged;
        _panels.PropertyChanged -= OnPanelsChanged;
        Filters.Dispose();
        All?.Dispose();
        _panels.Dispose();
    }

    private void OnPanelsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => OnPropertyChanged(nameof(Panel));

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(Subject));

        // Nothing left to show (a filter hid every row): the keys go back to the list.
        if (_isShown && !Panel.Detail.HasSelection && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }

    private static bool Run(System.Windows.Input.ICommand command)
    {
        if (!command.CanExecute(null))
        {
            return false;
        }

        command.Execute(null);
        return true;
    }
}
