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
/// project, newest first.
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

    private bool _isShown;

    /// <param name="connection">The connection whose pull requests it shows.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    public PullRequestsViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Panes = panes ?? new PaneFocus();
        Panel = new PullRequestPanel(connection, services, showOther: true, Panes.Opener);
        Panel.Detail.Selection.SelectionChanged += OnSelectionChanged;
        Filters = new PullRequestFilterBar(Panel);
        Views = new PullRequestViews(Panel, services.Settings);
        ListPane = new ListPaneWidth(services.Settings);
    }

    public PullRequestPanel Panel { get; }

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
    public object? MoveSelection(int delta) => Panel.Detail.MoveSelection(delta);

    /// <inheritdoc />
    public bool Lists(ItemRef item) => Panel.VisibleRows().Concat(Panel.IsAllActive ? [] : Panel.Other).Any(r => ((IPaneSubject)r).Ref == item);

    /// <inheritdoc />
    public bool SelectItem(ItemRef item) => Panel.StartAction(PullRequestPanel.SelectPullRequestAction + item.Id);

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
        Panel.Detail.UpdateTreeColumn();
    }

    public void OnShown()
    {
        _isShown = true;
        Panel.IsPageVisible = true;
    }

    public void OnHidden()
    {
        _isShown = false;
        Panel.IsPageVisible = false;
    }

    public void Refresh() => Panel.Refresh();

    public Task WhenLoadedAsync() => Panel.WhenLoadedAsync();

    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(ViewActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Views.Choose(name[ViewActionPrefix.Length..]);
        }

        if (name.StartsWith(FilterActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!PullRequestFilterRules.TryApply(name[FilterActionPrefix.Length..], Panel.Filter, out var filter))
            {
                return false;
            }

            Panel.Filter = filter;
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
                return Panel.StartAction(name);
        }
    }

    public Task RefreshAndWaitAsync() => Panel.RefreshAndWaitAsync();

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter by title or id").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        Panel.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        Filters.Dispose();
        Panel.Dispose();
    }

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
