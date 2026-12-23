using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The Deployments page: the deploy approvals waiting for me first (the Pipelines slice's <see cref="ApprovalPanel"/>,
/// left out when none wait), then every deploy target of the profile, one group per app, one row per environment
/// (<see cref="DeploymentTargetPanel"/>), and the selected approval's or target's detail pane. One selection across both
/// kinds, as on home. The targets and the approvals are leased only while the page is shown; the approvals' "newer run"
/// is judged by the targets.
/// </summary>
public sealed partial class DeploymentsViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IApprovalPage, IPanePage, IItemListPage, IDisposable
{
    /// <summary><c>--action filter:&lt;text&gt;</c> (or <c>filter:text=&lt;text&gt;</c>) sets the text filter; empty clears it.</summary>
    public const string FilterActionPrefix = "filter:";

    public const string ClearFiltersAction = "clear-filters";

    private readonly ActiveConnection _connection;
    private readonly AppServices _services;
    private readonly DeploymentApprovalTargets _approvalTargets;
    private readonly IRowSelection[] _selections;
    private bool _isShown;

    /// <param name="connection">The connection whose deploy targets it shows (its profile has some).</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    public DeploymentsViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Panes = panes ?? new PaneFocus();
        ListPane = new ListPaneWidth(services.Settings);
        Targets = new DeploymentTargetPanel(connection, services, Panes.Opener);
        Targets.Detail.Selection.AutoSelect = false;
        Targets.RowsChanged += OnRowsChanged;
        Targets.PropertyChanged += OnTargetsChanged;
        _approvalTargets = DeploymentApprovalTargets.For(connection, services.Sync)
            ?? throw new InvalidOperationException("The Deployments page needs a profile with deploy targets.");
        Approvals = new ApprovalPanel(connection, services, Targets.Refresh, Panes.Opener, _approvalTargets, showsOthers: true) { AutoSelect = false };
        Approvals.RowsChanged += OnRowsChanged;
        _selections = [Approvals.Detail.Selection, Targets.Detail.Selection];
        Approvals.Detail.Selection.SelectedRowChanged += OnApprovalRowChanged;
        foreach (var selection in _selections)
        {
            // After the panels' own detail view models have seen the change (they subscribed first).
            selection.SelectionChanged += OnSelectionChanged;
        }
    }

    /// <summary>Which pane has the focus (the window's).</summary>
    public PaneFocus Panes { get; }

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    /// <summary>The deploy targets by app and the selected one.</summary>
    public DeploymentTargetPanel Targets { get; }

    /// <summary>
    /// The deploy approvals waiting for me (the list home shows too, shared per connection: on this page they poll on
    /// their visible interval while it is shown).
    /// </summary>
    public ApprovalPanel Approvals { get; }

    ApprovalPanel? IApprovalPage.Approvals => Approvals;

    /// <summary>The text filter (bound to the box).</summary>
    public string FilterText
    {
        get => Targets.FilterText;
        set => Targets.FilterText = value ?? string.Empty;
    }

    public string Status => Targets.Status;

    /// <summary>Whether the detail pane shows a deploy approval.</summary>
    public bool ShowsApproval => Approvals.Detail.HasSelection;

    /// <summary>Whether the detail pane shows a deploy target.</summary>
    public bool ShowsTarget => Targets.Detail.HasSelection;

    /// <summary>Whether nothing is selected.</summary>
    public bool ShowsNothing => !ShowsApproval && !ShowsTarget;

    /// <summary>The selected row: an approval or a target, or null.</summary>
    public object? Selected => _selections.FirstOrDefault(s => s.HasSelection)?.SelectedItem;

    /// <summary>What the keys act on: <c>orders-api · Prod</c>, or an approval by its run's name.</summary>
    public string? SubjectName => Selected switch
    {
        DeploymentTargetRowViewModel target => target.Name,
        ApprovalRowViewModel approval => approval.Name,
        _ => null,
    };

    public IPaneSubject? Subject => Selected as IPaneSubject;

    public object? SubjectContent => ShowsApproval ? Approvals.Detail : ShowsTarget ? Targets.Detail : null;

    public IPaneLinks? Links => ShowsApproval ? Approvals.Detail.Links : ShowsTarget ? Targets.Detail.Links : null;

    public object? MoveSelection(int delta) => RowSelection.Move(_selections, delta);

    /// <inheritdoc />
    public bool Lists(ItemRef item) => ApprovalRow(item) is not null;

    /// <inheritdoc />
    public bool SelectItem(ItemRef item)
    {
        if (ApprovalRow(item) is not { } row)
        {
            return false;
        }

        Approvals.IsOthersOpen |= !Approvals.Rows.Contains(row);
        Approvals.Detail.Selection.SelectRow(row);
        return true;
    }

    private ApprovalRowViewModel? ApprovalRow(ItemRef item) =>
        Approvals.Rows.Concat(Approvals.HasOthers ? Approvals.OtherRows : []).FirstOrDefault(r => ((IPaneSubject)r).Ref == item);

    /// <summary>Right opens "Waiting for others" and Left closes it, when something waits there.</summary>
    public bool FoldSelection(int direction)
    {
        if (!Approvals.HasOthers || Approvals.IsOthersOpen == direction > 0)
        {
            return false;
        }

        Approvals.IsOthersOpen = direction > 0;
        return true;
    }

    public void OnShown()
    {
        _isShown = true;
        _approvalTargets.IsPageVisible = true;
        _approvalTargets.IsNeeded = true;
        Approvals.IsPageVisible = true;
        Targets.IsPageVisible = true;
        KeepSelection();
    }

    public void OnHidden()
    {
        _isShown = false;
        Targets.IsPageVisible = false;
        _approvalTargets.IsNeeded = false;
        _approvalTargets.IsPageVisible = false;
        Approvals.IsPageVisible = false;
    }

    [RelayCommand]
    public void Refresh()
    {
        Targets.Refresh();
        Approvals.Refresh();
    }

    public async Task WhenLoadedAsync()
    {
        await Task.WhenAll(Targets.WhenLoadedAsync(), Approvals.WhenLoadedAsync());

        // Deploy reads the version tags before its dialog shows.
        await Targets.Detail.WhenPreparedAsync();
    }

    /// <summary>
    /// Starts an action: <c>select-target[:key]</c>, <c>select-approval</c>, <c>select-superseded-approval</c>,
    /// <c>filter:</c>, <c>clear-filters</c>, else the selected kind's action.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(FilterActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var value = name[FilterActionPrefix.Length..];
            if (value.StartsWith("text=", StringComparison.OrdinalIgnoreCase))
            {
                value = value["text=".Length..];
            }

            FilterText = value.Trim();
            OnPropertyChanged(nameof(FilterText));
            return true;
        }

        if (string.Equals(name, ClearFiltersAction, StringComparison.OrdinalIgnoreCase))
        {
            FilterText = string.Empty;
            OnPropertyChanged(nameof(FilterText));
            return true;
        }

        if (DeploymentTargetPanel.IsSelectAction(name))
        {
            return Targets.StartAction(name);
        }

        if (ApprovalPanel.IsSelectAction(name))
        {
            return Approvals.StartAction(name);
        }

        return ShowsApproval ? Approvals.StartAction(name) : ShowsTarget && Targets.StartAction(name);
    }

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        foreach (var selection in _selections)
        {
            selection.SelectionChanged -= OnSelectionChanged;
        }

        Approvals.RowsChanged -= OnRowsChanged;
        Approvals.Detail.Selection.SelectedRowChanged -= OnApprovalRowChanged;
        Approvals.Dispose();
        Targets.RowsChanged -= OnRowsChanged;
        Targets.PropertyChanged -= OnTargetsChanged;
        Targets.Dispose();
        _approvalTargets.Dispose();
    }

    // The first row is selected until the user picks one; a selected row that left the lists (the panels then clear
    // it) is replaced by the first one shown.
    private void KeepSelection()
    {
        if (!_selections.Any(s => s.IsPicked))
        {
            _selections.FirstOrDefault(s => s.Count > 0)?.SelectFirst();
        }
    }

    private void OnRowsChanged(object? sender, EventArgs e) => KeepSelection();

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is IRowSelection { HasSelection: true } selected)
        {
            foreach (var other in _selections.Where(s => !ReferenceEquals(s, selected)))
            {
                other.Clear();
            }
        }

        Changed();

        // Nothing left to show (a filter hid every row): the keys go back to the list.
        if (_isShown && Selected is null && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }

    // An approval waiting for others is named by its run only once its group's read has come: the footer and the palette
    // follow the row.
    private void OnApprovalRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ApprovalRowViewModel.Snapshot))
        {
            OnPropertyChanged(nameof(SubjectName));
        }
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(ShowsApproval));
        OnPropertyChanged(nameof(ShowsTarget));
        OnPropertyChanged(nameof(ShowsNothing));
        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(Subject));
    }

    private void OnTargetsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeploymentTargetPanel.Status) or null)
        {
            OnPropertyChanged(nameof(Status));
        }
    }
}
