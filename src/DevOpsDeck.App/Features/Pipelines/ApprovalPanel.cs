using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The deploy approvals waiting for me and the selected one: the slice's public contract for any page that shows them.
/// Shown with <see cref="ApprovalSections"/> (the block, left out when nothing waits) and
/// <see cref="ApprovalDetailView"/> (bound to <see cref="Detail"/>); <see cref="ApprovalKeyboard"/> maps the keys.
/// </summary>
public sealed partial class ApprovalPanel : ObservableObject, IDisposable
{
    /// <summary><c>--action</c> name: selects the first approval.</summary>
    public const string SelectAction = "select-approval";

    /// <summary><c>--action</c> name: selects the first approval with a newer run (the warning), for a screenshot.</summary>
    public const string SelectSupersededAction = "select-superseded-approval";

    /// <summary><c>--action</c> name: opens the group of approvals waiting for others (the Deployments page).</summary>
    public const string ShowOthersAction = "show-other-approvals";

    /// <summary><c>--action</c> name: closes it.</summary>
    public const string HideOthersAction = "hide-other-approvals";

    /// <summary><c>--action select-other-approval[:n]</c>: opens the group and selects its first (or nth) row.</summary>
    public const string SelectOtherAction = "select-other-approval";

    private readonly ConnectionShared<ApprovalLists>.Lease _lease;
    private readonly IDisposable? _targets;
    private readonly AppServices _services;
    private readonly bool _showsOthers;

    // The kept approval as last read or listed, without my answer and the targets' verdict, which are added when it is shown.
    private ApprovalSnapshot? _keptRead;
    private readonly Dictionary<int, FinishedTimeline> _finishedTimelines = [];

    /// <param name="connection">The active connection.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="afterAnswer">Runs after an answer was sent, besides refreshing the approvals: the page refreshes the runs.</param>
    /// <param name="opener">Opens the detail pane's links beside (the window's navigator); null: in the browser.</param>
    /// <param name="targets">
    /// The deploy targets that judge the approvals' newer runs while the panel lives (the Deployments slice's,
    /// when the profile describes deployments); null: <see cref="ApprovalRules.Newer"/>.
    /// </param>
    /// <param name="showsOthers">Whether the page shows the group of approvals waiting for others (the Deployments page).</param>
    public ApprovalPanel(ActiveConnection connection, AppServices services, Action? afterAnswer = null, IItemOpener? opener = null, IApprovalTargets? targets = null, bool showsOthers = false)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _showsOthers = showsOthers;
        _lease = ApprovalLists.Acquire(connection, services.Sync);
        Lists = _lease.Value;
        Detail = new ApprovalDetailViewModel(new PipelineDetailHostWithOpener(Lists, opener), services.Actions, services.Launcher, services.Clipboard, VisibleRows, afterAnswer)
        {
            DeployTargets = services.DeployTargets,
            News = new ApprovalNews(connection, services.ApprovalContents, services.Time, services.Sync.Visibility) { IsShown = false },
        };
        Lists.PropertyChanged += OnListsChanged;
        Detail.Selection.KeptRead.PropertyChanged += (_, _) => Detail.Top.RefreshRead();
        Lists.RowsChanged += OnListRowsChanged;
        Detail.Selection.ReadKeptWith(services.Sync.Visibility, () => Lists.Source.Value, ReadKeptAsync, row => row.Snapshot is { Status: not (ApproverStatus.Pending or ApproverStatus.NotYet) });
        Rows.CollectionChanged += OnRowsChanged;
        OtherRows.CollectionChanged += OnRowsChanged;
        _targets = targets is null ? null : Lists.UseTargets(targets);
        Fill();
        Detail.Selection.Keep();
    }

    /// <summary>Raised after a refresh changed the rows and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    public ApprovalLists Lists { get; }

    public ApprovalDetailViewModel Detail { get; }

    /// <summary>The approvals waiting for me, with the kept one when it was here (<see cref="RowSelection{TRow}.Kept"/>).</summary>
    public RowGroup<ApprovalRowViewModel> Rows { get; } = [];

    /// <summary>Whether the panel selects the first row by itself. The home page turns it off: it keeps one selection.</summary>
    public bool AutoSelect
    {
        get => Detail.Selection.AutoSelect;
        set => Detail.Selection.AutoSelect = value;
    }

    /// <summary>The approvals waiting for others (the second group).</summary>
    public RowGroup<ApprovalRowViewModel> OtherRows { get; } = [];

    public bool HasRows => Rows.Count > 0;

    /// <summary>Whether the page has a group for others and something waits there.</summary>
    public bool HasOthers => _showsOthers && OtherRows.Count > 0;

    /// <summary>How many wait for others, also those past the cap.</summary>
    public int OthersCount => Math.Max(Lists.Value?.OthersTotal ?? 0, OtherRows.Listed);

    /// <summary>Whether the others' group is open: closed until opened, then open until the app closes.</summary>
    public bool IsOthersOpen
    {
        get => _showsOthers && _services.OtherApprovalsOpen;
        set
        {
            if (!_showsOthers || value == _services.OtherApprovalsOpen)
            {
                return;
            }

            _services.OtherApprovalsOpen = value;
            WantOthers();
            OthersChanged();
            Detail.Selection.Keep();
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether the others' rows show.</summary>
    public bool ShowsOtherRows => HasOthers && IsOthersOpen;

    /// <summary>The open group's failure to read the others' runs and stages, or null.</summary>
    public string? OthersError => ShowsOtherRows && Lists.Value?.OthersError is { } error
        ? $"Could not read the others' runs and stages: {error}"
        : null;

    /// <summary>What the open group leaves out: the cap, and a list call that may not have held everything.</summary>
    public string? OthersNote
    {
        get
        {
            if (!ShowsOtherRows || Lists.Value is not { } value)
            {
                return null;
            }

            var cap = value.OthersTotal > OtherRows.Listed ? $"Showing the {OtherRows.Listed} that have waited longest of {value.OthersTotal}." : null;
            var list = value.ListCapped ? $"Only {ApprovalRules.ListTop} pending approvals of the project are read." : null;
            return cap is null ? list : list is null ? cap : $"{cap} {list}";
        }
    }

    public string? Error => Lists.Error;

    /// <summary>Whether the block shows: something waits, or the list could not be read (its error).</summary>
    public bool IsShown => HasRows || HasOthers || Error is not null;

    /// <summary>Whether the page is shown: the list polls faster while any page showing it is.</summary>
    public bool IsPageVisible
    {
        get => _lease.IsPageVisible;
        set
        {
            _lease.IsPageVisible = value;
            WantOthers();
            Detail.Selection.IsShown = value;
            Detail.News.IsShown = value;
        }
    }

    /// <summary>Whether the page shows this project beside another that comes first on it (<see cref="ProjectPace"/>).</summary>
    public bool IsBeside
    {
        get => _lease.IsBeside;
        set => _lease.IsBeside = value;
    }

    /// <summary>Whether nothing is known of the list yet: never read or stored, and no failure says why. Beside another project it may wait for its turn.</summary>
    public bool IsUnread => Lists.Source.LastUpdated is null && Error is null;

    /// <summary>The rows in the order the page shows them, for j/k: a closed group's are left out.</summary>
    public IReadOnlyList<ApprovalRowViewModel> VisibleRows() => ShowsOtherRows ? [.. Rows, .. OtherRows] : [.. Rows];

    [RelayCommand]
    public void Refresh() => Lists.RefreshNow();

    public async Task WhenLoadedAsync()
    {
        await Lists.WhenLoadedAsync();
        await Lists.OthersRead;
        await Detail.Selection.KeptRead.Loaded;
    }

    /// <summary>Whether <paramref name="name"/> is one of the panel's own selecting actions.</summary>
    public static bool IsSelectAction(string name) =>
        string.Equals(name, SelectAction, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, SelectSupersededAction, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, ShowOthersAction, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, HideOthersAction, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, SelectOtherAction, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(SelectOtherAction + ":", StringComparison.OrdinalIgnoreCase);

    /// <summary>Starts an approval action on the selection, or <see cref="SelectAction"/> or <see cref="SelectSupersededAction"/>.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!IsSelectAction(name))
        {
            return Detail.StartAction(name);
        }

        if (string.Equals(name, ShowOthersAction, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, HideOthersAction, StringComparison.OrdinalIgnoreCase))
        {
            if (!HasOthers)
            {
                return false;
            }

            IsOthersOpen = string.Equals(name, ShowOthersAction, StringComparison.OrdinalIgnoreCase);
            return true;
        }

        if (name.StartsWith(SelectOtherAction, StringComparison.OrdinalIgnoreCase))
        {
            // select-other-approval, or select-other-approval:2 (1-based); it opens the group.
            var place = 1;
            if (!HasOthers
                || (name.Length > SelectOtherAction.Length && !int.TryParse(name.AsSpan(SelectOtherAction.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out place))
                || place < 1 || place > OtherRows.Count)
            {
                return false;
            }

            IsOthersOpen = true;
            Detail.Selection.SelectRow(OtherRows[place - 1]);
            return true;
        }

        var row = string.Equals(name, SelectAction, StringComparison.OrdinalIgnoreCase)
            ? Rows.FirstOrDefault()
            : Rows.FirstOrDefault(r => r.HasNewer);
        if (row is null)
        {
            return false;
        }

        Detail.Selection.SelectRow(row);
        return true;
    }

    public void Dispose()
    {
        Lists.PropertyChanged -= OnListsChanged;
        Lists.RowsChanged -= OnListRowsChanged;
        Rows.CollectionChanged -= OnRowsChanged;
        OtherRows.CollectionChanged -= OnRowsChanged;
        Lists.WantOthers(this, false);
        _targets?.Dispose();
        Detail.Dispose();
        _lease.Dispose();
    }

    private void WantOthers() => Lists.WantOthers(this, IsPageVisible && IsOthersOpen);

    private void OthersChanged()
    {
        OnPropertyChanged(nameof(HasOthers));
        OnPropertyChanged(nameof(OthersCount));
        OnPropertyChanged(nameof(IsOthersOpen));
        OnPropertyChanged(nameof(ShowsOtherRows));
        OnPropertyChanged(nameof(OthersError));
        OnPropertyChanged(nameof(OthersNote));
        OnPropertyChanged(nameof(IsShown));
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasRows));
        OthersChanged();
    }

    private void OnListRowsChanged(object? sender, EventArgs e)
    {
        // The selected approval moved to the others' closed group (I answered it, or someone else must now): the group
        // opens, so it stays selected.
        if (_showsOthers && !IsOthersOpen && Detail.Selected is { } selected
            && !Lists.Rows.Any(r => r.Id == selected.Id) && Lists.OtherRows.Any(r => r.Id == selected.Id))
        {
            _services.OtherApprovalsOpen = true;
            WantOthers();
        }

        Fill();
        OthersChanged();
        Detail.Selection.Keep();
        ShowKept();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Fill()
    {
        var selection = Detail.Selection;
        selection.Arrange((_showsOthers ? Lists.Rows.Concat(Lists.OtherRows) : Lists.Rows).Select(r => (object)r.Id), refreshed: true);
        selection.Fill(Rows, Lists.Rows);
        selection.Fill(OtherRows, Lists.OtherRows);
    }

    // My answer is known before any read (the approval left the list because of it), and the targets may have been read since.
    private void ShowKept()
    {
        if (Detail.Selection.Kept is not { Snapshot: { } shown } kept)
        {
            _keptRead = null;
            _finishedTimelines.Clear();
            return;
        }

        Show(kept, _keptRead?.Id == kept.Id ? _keptRead : shown);
        kept.KeptReason = KeptReason(kept) ?? kept.KeptReason;
    }

    private async Task<Func<string?>> ReadKeptAsync(ApprovalRowViewModel row, CancellationToken cancellationToken)
    {
        var read = await LoadApprovals.ByIdAsync(Lists.Connection, row.Id, cancellationToken, _finishedTimelines);
        return () =>
        {
            _keptRead = read;
            Show(row, read);
            row.RecordFetch(_services.Time.GetUtcNow());
            return KeptReason(row);
        };
    }

    private void Show(ApprovalRowViewModel row, ApprovalSnapshot approval) =>
        row.Update(Lists.Judged(approval), _services.Time.GetUtcNow());

    // Why the kept approval left; null when what was read does not say.
    private static string? KeptReason(ApprovalRowViewModel row) => row.Snapshot switch
    {
        { Answer.Mine: ApproverStatus.Rejected } or { MyAnswer: ApproverStatus.Rejected } => "Rejected by you",
        // How it ended matters more than that I approved it.
        { Status: ApproverStatus.Skipped or ApproverStatus.Canceled or ApproverStatus.TimedOut } approval => WordText.Capital(PipelineRunRules.StatusText(approval.Status)),
        { MyAnswer: ApproverStatus.Approved, Status: ApproverStatus.Rejected } => "Rejected",
        { MyAnswer: ApproverStatus.Approved } => "Approved by you",
        { Status: ApproverStatus.Approved or ApproverStatus.Rejected } => "Answered",
        { Status: ApproverStatus.Unknown or ApproverStatus.Pending or ApproverStatus.NotYet } or null => null,
    };

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(IsShown));
        Detail.Top.RefreshRead();
    }
}
