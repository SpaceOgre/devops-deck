using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// The Merge queue page: the queue in order, one group per repository and target branch, then the pull requests that
/// failed in it, and the selected pull request's detail pane (the pull request slice's, under the queue's own strip with
/// Make priority and Remove priority). It reads only while shown.
/// </summary>
public sealed class MergeQueueViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IPanePage, IDisposable
{
    /// <summary><c>--action select-pull-request:4840</c> selects that pull request in the queue.</summary>
    public const string SelectPullRequestAction = "select-pull-request:";

    /// <summary><c>--action queue:orders-api → main</c> shows that queue only; <c>queue:all</c> every queue.</summary>
    public const string QueueAction = "queue:";

    /// <summary><c>--action forget-queue:orders-api → main</c> forgets that empty queue (as its Forget button).</summary>
    public const string ForgetQueueAction = "forget-queue:";

    /// <summary><c>--action filter:orders</c> (or <c>filter:text=orders</c>) filters the rows (as typed in the filter box).</summary>
    public const string FilterAction = "filter:";

    /// <summary><c>--action clear-filters</c> empties the filter box.</summary>
    public const string ClearFiltersAction = "clear-filters";

    private bool _isShown;

    /// <param name="connection">The connection whose merge queue it shows (its profile has one).</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus; a new one when left out (tests).</param>
    public MergeQueueViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Panes = panes ?? new PaneFocus();
        ListPane = new ListPaneWidth(services.Settings);
        Panel = new MergeQueuePanel(connection, services, Panes.Opener);
        Panel.Detail.Selection.SelectionChanged += OnSelectionChanged;
    }

    public MergeQueuePanel Panel { get; }

    public PaneFocus Panes { get; }

    /// <inheritdoc />
    public ProjectSwitch? Projects => Panes.Projects;

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    /// <summary>The selected pull request (<c>!4821</c>), or null.</summary>
    public string? SubjectName => Panel.Detail.Selected?.IdText;

    /// <summary>The pull request slice's row: the side pane's selection tab in a narrow window.</summary>
    public IPaneSubject? Subject => Panel.Detail.Selected?.PullRequest;

    public void ClaimSelection() => Panel.Detail.Selection.Claim();

    /// <summary>
    /// The pull request slice's detail pane, so the palette lists the pull request's commands for it; the priority
    /// commands are the page's (<see cref="MergeQueueFeature"/>).
    /// </summary>
    public object? SubjectContent => Panel.Detail.HasSelection ? Panel.Detail.PullRequest : null;

    public IPaneLinks? Links => Panel.Detail.HasSelection ? Panel.Detail.PullRequest.PaneLinks : null;

    public object? MoveSelection(int delta) => Panel.Detail.MoveSelection(delta);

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

    /// <summary>The filter box's text (the panel's).</summary>
    public string FilterText
    {
        get => Panel.FilterText;
        set
        {
            if (Panel.FilterText != (value ?? string.Empty))
            {
                Panel.FilterText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// <c>select-pull-request:&lt;id&gt;</c>, <c>queue:&lt;repository → branch&gt;</c> or <c>queue:all</c>,
    /// <c>filter:&lt;text&gt;</c>, <c>clear-filters</c>, the priority actions, else the pull request pane's action.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(QueueAction, StringComparison.OrdinalIgnoreCase))
        {
            return Panel.ChooseQueue(name[QueueAction.Length..].Trim());
        }

        if (name.StartsWith(ForgetQueueAction, StringComparison.OrdinalIgnoreCase))
        {
            return Panel.ForgetQueue(name[ForgetQueueAction.Length..]);
        }

        if (name.StartsWith(FilterAction, StringComparison.OrdinalIgnoreCase))
        {
            var text = name[FilterAction.Length..];
            FilterText = (text.StartsWith("text=", StringComparison.OrdinalIgnoreCase) ? text["text=".Length..] : text).Trim();
            return true;
        }

        if (string.Equals(name, ClearFiltersAction, StringComparison.OrdinalIgnoreCase))
        {
            FilterText = string.Empty;
            return true;
        }

        if (name.StartsWith(SelectPullRequestAction, StringComparison.OrdinalIgnoreCase))
        {
            var text = name[SelectPullRequestAction.Length..].TrimStart('!');
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || Panel.VisibleRows().FirstOrDefault(r => r.Id == id) is not { } row)
            {
                return false;
            }

            Panel.Detail.Selection.SelectRow(row);
            return true;
        }

        return Panel.Detail.StartAction(name);
    }

    public void Dispose()
    {
        Panel.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        Panel.Dispose();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(Subject));
        if (_isShown && !Panel.Detail.HasSelection && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }
}
