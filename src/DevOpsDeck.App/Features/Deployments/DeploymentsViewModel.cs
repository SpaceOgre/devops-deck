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
/// left out when none wait), then every deploy target of the profile, one group per app, one card or row per environment
/// (<see cref="DeploymentTargetPanel"/>), and the selected approval's or target's detail pane. One selection across both
/// kinds, as on home. The targets and the approvals are leased only while the page is shown; the approvals' "newer run"
/// is judged by the targets. While Azure DevOps refuses the approvals they are neither shown nor read here.
/// </summary>
public sealed partial class DeploymentsViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IApprovalPage, IPanePage, IItemListPage, IDisposable
{
    /// <summary><c>--action filter:&lt;text&gt;</c> (or <c>filter:text=&lt;text&gt;</c>) sets the text filter; empty clears it.</summary>
    public const string FilterActionPrefix = "filter:";

    public const string ClearFiltersAction = "clear-filters";

    private readonly ActiveConnection _connection;
    private readonly AppServices _services;
    private DeploymentApprovalTargets? _approvalTargets;
    private IRowSelection[] _selections = [];
    private bool _isShown;

    // The approvals were read, so the first row chosen by itself is no longer replaced by one that arrives later.
    private bool _isChosen;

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
        // After the panel's own detail view model has seen the change (it subscribed first).
        Targets.Detail.Selection.SelectionChanged += OnSelectionChanged;
        Targets.WaitsFor = WaitsFor;
        ShowApprovals(services.Settings.Current);
        services.Settings.Changed += OnSettingsChanged;
    }

    // Gives the page its approvals, or takes them, as home's block of them: refused, unless that block is shown anyway.
    private void ShowApprovals(AppSettings settings)
    {
        var leftOut = PipelinesFeature.AreApprovalsLeftOut(settings, _connection.Key);
        if (!leftOut && Approvals is null)
        {
            _approvalTargets = DeploymentApprovalTargets.For(_connection, _services.Sync, _services.Settings)
                ?? throw new InvalidOperationException("The Deployments page needs a profile with deploy targets.");
            _approvalTargets.IsPageVisible = _isShown;
            _approvalTargets.IsNeeded = _isShown;
            var panel = new ApprovalPanel(_connection, _services, Targets.Refresh, Panes.Opener, _approvalTargets, showsOthers: true) { AutoSelect = false, IsPageVisible = _isShown };
            panel.RowsChanged += OnApprovalsChanged;
            panel.Detail.Selection.SelectedRowChanged += OnApprovalRowChanged;
            panel.Detail.Selection.SelectionChanged += OnSelectionChanged;
            Approvals = panel;
        }
        else if (leftOut)
        {
            RemoveApprovals();
        }

        _selections = Approvals is { } approvals ? [approvals.Detail.Selection, Targets.Detail.Selection] : [Targets.Detail.Selection];
    }

    private void RemoveApprovals()
    {
        if (Approvals is not { } panel)
        {
            return;
        }

        Approvals = null;
        panel.RowsChanged -= OnApprovalsChanged;
        panel.Detail.Selection.SelectedRowChanged -= OnApprovalRowChanged;
        panel.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        panel.Dispose();
        _approvalTargets?.Dispose();
        _approvalTargets = null;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        // The settings of another connection say nothing of this one's.
        if (_services.Connection.Primary is not null && !ReferenceEquals(_services.Connection.Now(_connection), _connection))
        {
            return;
        }

        var before = Approvals;
        ShowApprovals(settings);
        if (!ReferenceEquals(before, Approvals))
        {
            Targets.ShowCards();
            KeepSelection();
            Changed();
        }
    }

    // Whose an approval is, as the two groups above the targets have it.
    private ApprovalWaitsFor WaitsFor(Guid approval) =>
        Approvals?.Lists is not { } lists ? ApprovalWaitsFor.NotKnown
        : lists.Rows.Any(r => r.Id == approval) ? ApprovalWaitsFor.Me
        : lists.OtherRows.Any(r => r.Id == approval) ? ApprovalWaitsFor.Others
        : ApprovalWaitsFor.NotKnown;

    private void OnApprovalsChanged(object? sender, EventArgs e)
    {
        Targets.ShowCards();
        KeepSelection();
    }

    /// <summary>Which pane has the focus (the window's).</summary>
    public PaneFocus Panes { get; }

    /// <inheritdoc />
    public ProjectSwitch? Projects => Panes.Projects;

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    /// <summary>The deploy targets by app and the selected one.</summary>
    public DeploymentTargetPanel Targets { get; }

    /// <summary>
    /// The deploy approvals waiting for me (the list home shows too, shared per connection: on this page they poll on
    /// their visible interval while it is shown). Null while they are left out for lack of access.
    /// </summary>
    [ObservableProperty]
    public partial ApprovalPanel? Approvals { get; private set; }

    /// <summary>The text filter (bound to the box).</summary>
    public string FilterText
    {
        get => Targets.FilterText;
        set => Targets.FilterText = value ?? string.Empty;
    }

    public string Status => Targets.Status;

    /// <summary>Whether the detail pane shows a deploy approval.</summary>
    public bool ShowsApproval => Approvals?.Detail.HasSelection == true;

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

    public void ClaimSelection() => _selections.FirstOrDefault(s => s.HasSelection)?.Claim();

    public object? SubjectContent => ShowsApproval ? Approvals!.Detail : ShowsTarget ? Targets.Detail : null;

    public IPaneLinks? Links => ShowsApproval ? Approvals!.Detail.Links : ShowsTarget ? Targets.Detail.Links : null;

    public object? MoveSelection(int delta)
    {
        Targets.ForgetLine();
        return RowSelection.Move(_selections, delta);
    }

    /// <summary>
    /// Up and Down among the cards go to the app above or below, in the same column, and from the first app to the approvals;
    /// anywhere else one row on.
    /// </summary>
    public object? MoveLine(int delta)
    {
        if (!ShowsCard)
        {
            return MoveSelection(delta);
        }

        var steps = Targets.StepsToLine(delta);
        return steps == 0 && delta < 0 && _selections.Length > 1 && _selections[0].Count > 0
            ? MoveSelection(-1 - ((IRowSelection)Targets.Detail.Selection).SelectedIndex)
            : RowSelection.Move(_selections, steps);
    }

    private bool ShowsCard => Targets.ShowsCards && ShowsTarget;

    /// <inheritdoc />
    public bool Lists(ItemRef item) => ApprovalRow(item) is not null;

    /// <inheritdoc />
    public bool SelectItem(ItemRef item)
    {
        if (Approvals is not { } approvals || ApprovalRow(item) is not { } row)
        {
            return false;
        }

        approvals.IsOthersOpen |= !approvals.Rows.Contains(row);
        approvals.Detail.Selection.SelectRow(row);
        return true;
    }

    private ApprovalRowViewModel? ApprovalRow(ItemRef item) =>
        Approvals is { } approvals
            ? approvals.Rows.Concat(approvals.HasOthers ? approvals.OtherRows : []).FirstOrDefault(r => ((IPaneSubject)r).Ref == item)
            : null;

    /// <summary>
    /// Among the cards, Left and Right go to the app's environment beside it; anywhere else Right opens "Waiting for others"
    /// and Left closes it, when something waits there.
    /// </summary>
    public bool FoldSelection(int direction)
    {
        if (ShowsCard)
        {
            MoveSelection(Targets.StepsAside(direction));
            return true;
        }

        if (Approvals is not { HasOthers: true } approvals || approvals.IsOthersOpen == direction > 0)
        {
            return false;
        }

        approvals.IsOthersOpen = direction > 0;
        return true;
    }

    public void OnShown()
    {
        _isShown = true;
        _approvalTargets?.IsPageVisible = true;
        _approvalTargets?.IsNeeded = true;
        Approvals?.IsPageVisible = true;
        Targets.IsPageVisible = true;
        KeepSelection();
    }

    public void OnHidden()
    {
        _isShown = false;
        Targets.IsPageVisible = false;
        _approvalTargets?.IsNeeded = false;
        _approvalTargets?.IsPageVisible = false;
        Approvals?.IsPageVisible = false;
    }

    [RelayCommand]
    public void Refresh()
    {
        Targets.Refresh();
        Approvals?.Refresh();
    }

    public async Task WhenLoadedAsync()
    {
        await Task.WhenAll(Targets.WhenLoadedAsync(), Approvals?.WhenLoadedAsync() ?? Task.CompletedTask);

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
            return Approvals?.StartAction(name) == true;
        }

        return ShowsApproval ? Approvals!.StartAction(name) : ShowsTarget && Targets.StartAction(name);
    }

    /// <summary>Raised when the filter box should take the keyboard (the palette's "filter").</summary>
    public event EventHandler? FilterFocusRequested;

    public void RequestFilterFocus() => FilterFocusRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _services.Settings.Changed -= OnSettingsChanged;
        Targets.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        RemoveApprovals();
        Targets.RowsChanged -= OnRowsChanged;
        Targets.PropertyChanged -= OnTargetsChanged;
        Targets.Dispose();
    }

    // The first row is selected, and stays until the user picks another or it leaves the lists (the panels then clear it),
    // whatever comes before it later or in the other form. Only an approval read after the targets, when the page opens,
    // still takes the place of a target.
    private void KeepSelection()
    {
        var first = _selections.FirstOrDefault(s => s.Count > 0);
        var held = _selections.FirstOrDefault(s => s.HasSelection);
        if (held is null || (!_isChosen && !held.IsPicked && !ReferenceEquals(held, first)))
        {
            first?.SelectFirst();
        }

        _isChosen |= Approvals is null || Approvals.Lists.Source is { HasRefreshed: true } or { LastError: not null };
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
