using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The pull request groups and the selected one: the slice's public contract for any page that shows them. The
/// Pull requests page shows all three groups ("Needs my review", "Created by me" and a collapsed "Other": drafts
/// and pull requests I already voted on); the home page only the first two. Shown with
/// <see cref="PullRequestSections"/> (the groups) and <see cref="PullRequestDetailView"/> (bound to
/// <see cref="Detail"/>), with <see cref="PullRequestKeyboard"/> attached to the page.
/// The Pull requests page also sets a <see cref="Scope"/> (Mine, or All active: every active pull request of the project,
/// read only while that scope is shown) and a <see cref="Filter"/>, applied in memory: the groups it shows
/// (<see cref="NeedsMyReview"/>, <see cref="CreatedByMe"/>, <see cref="Other"/>, <see cref="AllActive"/>) hold the rows
/// that match, updated in place once a whole refresh or a filter change is applied, and the selection is kept then (a row
/// the filter hides gives way to the first one shown). Home sets neither: Mine, unfiltered.
/// </summary>
public sealed partial class PullRequestPanel : ObservableObject, IPullRequestList, IProjectPanel
{
    private readonly ConnectionShared<PullRequestLists>.Lease _lease;
    private readonly ActiveConnection _connection;
    private readonly SyncEngine _sync;
    private readonly KeptPullRequest _kept;
    private ConnectionShared<AllPullRequestLists>.Lease? _allLease;
    private ConnectionShared<AbandonedPullRequestLists>.Lease? _abandonedLease;

    // A refresh of the active lists took the selected pull request out while the "Abandoned" group is shown: it may have
    // been abandoned, so the abandoned list is read again and the selection waits for that read: one started after the
    // ask (an answer already on its way may have read before it was abandoned). Then it is re-selected in that group when
    // it is there, else the first row is, as always, also when the read failed. Each wait has a number, so a wait given up
    // (a filter or scope change, the row back in an active list) ends nothing when its read answers later. While the page
    // is hidden there is no abandoned list: the wait starts once the page is shown again (`_waitOnShow`).
    private bool _awaitingAbandoned;
    private bool _waitOnShow;
    private int _abandonedWait;

    // A pull request just reactivated: until the lists asked again have answered, one of them may have dropped it before
    // the other has it, so the selection stays on it.
    private int? _reactivated;
    private readonly DraftMarks _drafts;
    private int _reactivationWait;

    /// <param name="connection">The active connection.</param>
    /// <param name="services">The app's services (action pipeline, browser).</param>
    /// <param name="showOther">Whether the page offers the "Other" group.</param>
    /// <param name="opener">Opens the detail pane's links beside (the window's navigator); null: in the browser.</param>
    public PullRequestPanel(ActiveConnection connection, AppServices services, bool showOther, IItemOpener? opener = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(services);
        ShowOther = showOther;
        _connection = connection;
        _sync = services.Sync;
        _lease = PullRequestLists.Acquire(connection, services.Sync);
        Lists = _lease.Value;
        Detail = new PullRequestDetailViewModel(new PullRequestDetailHostWithOpener(Lists, opener), services.Actions, services.Launcher, services.Clipboard, VisibleRows, services.Settings)
        {
            Local = services.Checkouts,
            Claude = services.Claude,
            Top = { Tagging = TagContext.For(services, connection) },
            DescriptionImages = new DescriptionImages(connection.Http, services.AnonymousHttp, services.Time),
            WorkItemLinks = new LinkedWorkItems(connection, services.Sync.Store, services.Time),
            ViewedFiles = services.ViewedFiles,
            CommentDrafts = services.CommentDrafts.For(connection.CacheKey),
            DetailsReadSince = mark => _kept?.ReadByIdSince(mark) == true,
        };
        _kept = new KeptPullRequest(this, connection);
        _drafts = new DraftMarks(services.CommentDrafts.For(connection.CacheKey), connection);
        Detail.Selection.ReadKeptWith(services.Sync.Visibility, ListRead, _kept.ReadAsync, KeptPullRequest.IsFinal);
        Detail.Selection.KeptLeft += OnKeptLeft;
        Lists.PropertyChanged += OnListsChanged;
        Lists.RowsChanged += OnListRowsChanged;
        Lists.AllActiveRefreshRequested += OnAllActiveRefreshRequested;
        Lists.ReactivationRequested += OnReactivationRequested;
        Detail.Selection.SelectionChanged += OnSelectionMoved;
        ApplyFilter(refreshed: true);
        Detail.Selection.Keep();
    }

    /// <summary>Raised after a refresh changed the groups' rows and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    public PullRequestLists Lists { get; }

    public PullRequestDetailViewModel Detail { get; }

    public ActiveConnection Connection => _connection;

    /// <inheritdoc />
    public IRowSelection Selection => Detail.Selection;

    /// <summary>"Needs my review" as shown: the rows that match the filter.</summary>
    public RowGroup<PullRequestRowViewModel> NeedsMyReview { get; } = [];

    /// <summary>"Created by me" as shown.</summary>
    public RowGroup<PullRequestRowViewModel> CreatedByMe { get; } = [];

    /// <summary>"Other" as shown.</summary>
    public RowGroup<PullRequestRowViewModel> Other { get; } = [];

    /// <summary>All active as shown (empty in the Mine scope): every active pull request that matches, newest first.</summary>
    public RowGroup<PullRequestRowViewModel> AllActive { get; } = [];

    /// <summary>
    /// "Abandoned" as shown, last on the page: while <see cref="PullRequestFilter.Abandoned"/> is on and the page offers it
    /// (<see cref="ShowOther"/>: the Pull requests page, not home), the pull requests abandoned in the last 30 days of the
    /// scope (mine: created by me or with me as a reviewer; All active: the whole project's) that match the other filters.
    /// </summary>
    public RowGroup<PullRequestRowViewModel> Abandoned { get; } = [];

    /// <summary>Which pull requests are listed: Mine (the groups) or All active. Changing it keeps the selection's rules.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMine), nameof(IsAllActive), nameof(ShowsFoldControls), nameof(Error), nameof(Status), nameof(AbandonedTitle))]
    public partial PullRequestScope Scope { get; set; }

    public bool IsMine => Scope == PullRequestScope.Mine;

    public bool IsAllActive => Scope == PullRequestScope.AllActive;

    /// <summary>The filters, applied in memory to the rows of the scope.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered), nameof(ShowsAbandoned))]
    public partial PullRequestFilter Filter { get; set; } = PullRequestFilter.None;

    /// <summary>
    /// Whether a filter narrows the rows: any but <see cref="PullRequestFilter.Abandoned"/>, which adds a group and hides
    /// nothing (the empty groups' lines and "No pull request matches" go by this).
    /// </summary>
    public bool IsFiltered => Filter.Narrows;

    /// <summary>Whether the "Abandoned" group is shown: its tick is on, on the Pull requests page.</summary>
    public bool ShowsAbandoned => ShowOther && Filter.Abandoned;

    /// <summary>The abandoned list the page holds a lease on (tick on and page shown), else null.</summary>
    public AbandonedPullRequestLists? AbandonedLists => _abandonedLease?.Value;

    /// <summary>The group's title: which abandoned pull requests it holds, by the scope.</summary>
    public string AbandonedTitle => IsAllActive ? "Abandoned in the project" : "Abandoned";

    /// <summary>The group's line under its rows (<see cref="AbandonedText.Note"/>).</summary>
    public string? AbandonedNote => ShowsAbandoned && AbandonedLists is { } lists ? AbandonedText.Note(lists, Abandoned.Listed, IsFiltered) : null;

    /// <summary>What the "Abandoned" chip adds while the tick is on (<see cref="AbandonedText.Cue"/>). Null without the group.</summary>
    public string? AbandonedCue => ShowsAbandoned && AbandonedLists is { } lists ? AbandonedText.Cue([lists], Abandoned.Listed) : null;

    /// <summary>Why the abandoned list's last refresh failed (shown in the group), or null.</summary>
    public string? AbandonedError => ShowsAbandoned ? AbandonedLists?.Error : null;

    /// <summary>All active, while that scope is shown; null otherwise.</summary>
    public AllPullRequestLists? AllLists => _allLease?.Value;

    /// <summary>The one line in place of the rows when the filters hide every one: null otherwise.</summary>
    public string? NoMatchText => IsFiltered && ShownCount == 0 && ScopeRows().Count > 0
        ? "No pull request matches the filters."
        : null;

    /// <summary>All active's line when the list stopped at its cap, else null.</summary>
    public string? AllActiveCutText => IsAllActive && AllLists?.MayHaveMore == true
        ? $"Showing the first {LoadPullRequests.MaxAllActive.ToString(System.Globalization.CultureInfo.InvariantCulture)}, newest first. Filters apply to these."
        : null;

    /// <summary>All active's line when the project has no active pull request at all.</summary>
    public bool IsAllActiveEmpty => IsAllActive && AllLists is { } all && all.Source.LastUpdated is not null && all.Rows.Count == 0;

    /// <summary>The rows the scope has loaded, before the filter: what the filter's choices come from.</summary>
    public IReadOnlyList<PullRequestRowViewModel> ScopeRows() => IsAllActive
        ? (IReadOnlyList<PullRequestRowViewModel>?)AllLists?.Rows ?? []
        : [.. Lists.NeedsMyReview, .. Lists.CreatedByMe, .. ShowOther ? Lists.Other : []];

    /// <summary>The rows the filter's choices come from: the scope's, and the abandoned ones while that group is shown.</summary>
    public IReadOnlyList<PullRequestRowViewModel> ChoiceRows() =>
        ShowsAbandoned && AbandonedLists is { } abandoned ? [.. ScopeRows(), .. abandoned.Rows] : ScopeRows();

    /// <summary>How many rows of the scope match the filter.</summary>
    public int ShownCount => IsAllActive ? AllActive.Listed : NeedsMyReview.Listed + CreatedByMe.Listed + (ShowOther ? Other.Listed : 0);

    /// <summary>Whether the page offers the "Other" group at all.</summary>
    public bool ShowOther { get; }

    /// <summary>
    /// Whether the panel selects the first row by itself (and again when the selected row goes). The home page turns
    /// it off: it keeps one selection across pull requests and work items.
    /// </summary>
    public bool AutoSelect
    {
        get => Detail.Selection.AutoSelect;
        set => Detail.Selection.AutoSelect = value;
    }

    /// <summary>Whether the "Other" group is open.</summary>
    [ObservableProperty]
    public partial bool IsOtherExpanded { get; set; }

    /// <summary>The count beside "Needs my review"; null while nothing was read, as 0 would say that there is none.</summary>
    public string? NeedsMyReviewCount => CountOf(NeedsMyReview);

    /// <summary>The count beside "Created by me", as <see cref="NeedsMyReviewCount"/>.</summary>
    public string? CreatedByMeCount => CountOf(CreatedByMe);

    private string? CountOf(RowGroup<PullRequestRowViewModel> rows) =>
        rows.Listed == 0 && ShownAt is null ? null : rows.Listed.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"Nothing waits for your review." shows: the group is empty and no filter hides its rows.</summary>
    public bool IsNeedsMyReviewEmpty => NeedsMyReview.Count == 0 && !IsFiltered && (ShownAt is not null || Error is null);

    public bool IsCreatedByMeEmpty => CreatedByMe.Count == 0 && !IsFiltered && (ShownAt is not null || Error is null);

    public string? Error => IsAllActive ? AllLists?.Error : Lists.Error;

    public string Status => IsAllActive ? AllLists?.Status ?? string.Empty : Lists.Status;

    /// <summary>Whether the page is shown: the lists poll faster while any page showing them is.</summary>
    public bool IsPageVisible
    {
        get => _lease.IsPageVisible;
        set
        {
            _lease.IsPageVisible = value;
            _allLease?.IsPageVisible = value;
            UpdateAbandonedLease();
            Detail.Selection.IsShown = value;
        }
    }

    /// <summary>Whether the page shows this project beside another that comes first on it (<see cref="ProjectPace"/>).</summary>
    public bool IsBeside
    {
        get => _lease.IsBeside;
        set
        {
            _lease.IsBeside = value;
            _allLease?.IsBeside = value;
            _abandonedLease?.IsBeside = value;
        }
    }

    /// <summary>Whether nothing is known of the list yet: never read or stored, and no failure says why. Beside another project it may wait for its turn.</summary>
    public bool IsUnread => ShownAt is null && Error is null;

    /// <summary>When the lists of the scope were read, the older of them; null when one never was.</summary>
    public DateTimeOffset? ShownAt => IsAllActive ? AllLists?.Source.LastUpdated
        : Lists.CreatedSource.LastUpdated is { } created && Lists.ReviewingSource.LastUpdated is { } reviewing ? (created < reviewing ? created : reviewing) : null;

    /// <summary>Whether a list of the scope is being read now.</summary>
    public bool IsReading => IsAllActive ? AllLists?.IsRefreshing == true : Lists.IsRefreshing;

    [RelayCommand]
    public void Refresh()
    {
        if (IsAllActive)
        {
            AllLists?.RefreshNow();
        }
        else
        {
            Lists.RefreshAll();
        }

        AbandonedLists?.RefreshNow();
    }

    /// <summary>
    /// Refreshes both lists and completes once both are applied and the selected row's reloads (threads, commits, work
    /// items) are done: what the timing probe waits for.
    /// </summary>
    public async Task RefreshAndWaitAsync()
    {
        var created = NextValueAsync(Lists.CreatedSource);
        var reviewing = NextValueAsync(Lists.ReviewingSource);
        Lists.RefreshNow();
        await Task.WhenAll(created, reviewing);
        await Detail.AllLoaded;
    }

    // The next value the source applies: raised after the lists' own handler, which keeps the selection and starts the
    // selected row's reloads.
    private static Task NextValueAsync(SyncSource<PullRequestList> source)
    {
        var done = new TaskCompletionSource();
        void OnValue(object? sender, PullRequestList value)
        {
            source.ValueChanged -= OnValue;
            done.TrySetResult();
        }

        source.ValueChanged += OnValue;
        return done.Task;
    }

    [RelayCommand]
    public void ToggleOther() => IsOtherExpanded = ShowOther && !IsOtherExpanded;

    public bool ShowsFoldControls => ShowOther && IsMine;

    [RelayCommand]
    public void ExpandAllGroups() => IsOtherExpanded = ShowsFoldControls;

    [RelayCommand]
    public void CollapseAllGroups() => IsOtherExpanded = false;

    /// <summary><c>--action</c> name: opens "Other" and selects its first row (which loads its details).</summary>
    public const string SelectOtherAction = "select-other";

    /// <summary><c>--action</c> name: selects my first draft in Created by me (for Publish).</summary>
    public const string SelectDraftAction = "select-draft";

    /// <summary>
    /// <c>--action</c> name prefix: <c>select-pull-request:4809</c> selects that pull request in the groups the page
    /// shows (opening Other when it is there), and its whole description loads.
    /// </summary>
    public const string SelectPullRequestAction = "select-pull-request:";

    /// <summary>Whether <paramref name="name"/> selects a row, rather than doing something with the selected one.</summary>
    public static bool IsSelectAction(string name) => name is not null
        && (name.StartsWith(SelectPullRequestAction, StringComparison.OrdinalIgnoreCase) || name.ToLowerInvariant() is SelectOtherAction or SelectDraftAction);

    /// <summary>
    /// Completes once both lists have loaded and the selected row's own loads (its details, its whole description, its
    /// threads, commits and linked work items), if any, are done.
    /// </summary>
    public async Task WhenLoadedAsync()
    {
        await Lists.WhenLoadedAsync();
        if (AllLists is { } all)
        {
            await all.WhenLoadedAsync();
        }

        if (AbandonedLists is { } abandoned)
        {
            await abandoned.WhenLoadedAsync();
        }

        await Detail.Selection.KeptRead.Loaded;
        await Detail.AllLoaded;
    }

    /// <summary>Starts a pull request action on the selection, or <see cref="SelectOtherAction"/> or <see cref="SelectDraftAction"/>.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(SelectPullRequestAction, StringComparison.OrdinalIgnoreCase))
        {
            return SelectPullRequest(name[SelectPullRequestAction.Length..]);
        }

        if (string.Equals(name, SelectDraftAction, StringComparison.OrdinalIgnoreCase))
        {
            if (CreatedByMe.FirstOrDefault(r => r.Snapshot?.IsDraft == true) is not { } draft)
            {
                return false;
            }

            Detail.Selection.SelectRow(draft);
            return true;
        }

        if (!string.Equals(name, SelectOtherAction, StringComparison.OrdinalIgnoreCase))
        {
            return Detail.StartAction(name);
        }

        if (!ShowOther || Other.Count == 0)
        {
            return false;
        }

        IsOtherExpanded = true;
        Detail.Selection.SelectRow(Other[0]);
        return true;
    }

    private bool SelectPullRequest(string idText)
    {
        if (!int.TryParse(idText.TrimStart('!'), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
        {
            return false;
        }

        var inOther = ShowOther ? Other.FirstOrDefault(r => r.Id == id) : null;
        var row = NeedsMyReview.Concat(CreatedByMe).Concat(AllActive).FirstOrDefault(r => r.Id == id) ?? inOther
            ?? Abandoned.FirstOrDefault(r => r.Id == id);
        if (row is null)
        {
            return false;
        }

        if (row == inOther)
        {
            IsOtherExpanded = true;
        }

        Detail.Selection.SelectRow(row);
        return true;
    }

    /// <summary>
    /// The rows in the order the page shows them, for j/k: needs my review, created by me, then other when open (or All
    /// active), then abandoned when shown.
    /// </summary>
    public IReadOnlyList<PullRequestRowViewModel> VisibleRows() => IsAllActive
        ? [.. AllActive, .. Abandoned]
        : [.. NeedsMyReview, .. CreatedByMe, .. IsOtherExpanded ? Other : [], .. Abandoned];

    public void Dispose()
    {
        Lists.PropertyChanged -= OnListsChanged;
        Lists.RowsChanged -= OnListRowsChanged;
        Lists.AllActiveRefreshRequested -= OnAllActiveRefreshRequested;
        Lists.ReactivationRequested -= OnReactivationRequested;
        Detail.Selection.SelectionChanged -= OnSelectionMoved;
        Detail.Selection.KeptLeft -= OnKeptLeft;
        _reactivationWait++;
        ReleaseAllActive();
        ReleaseAbandoned();
        Detail.Dispose();
        _drafts.Dispose();
        _lease.Dispose();
    }

    partial void OnScopeChanged(PullRequestScope value)
    {
        if (value == PullRequestScope.AllActive && _allLease is null)
        {
            _allLease = AllPullRequestLists.Acquire(_connection, _sync);
            _allLease.IsBeside = IsBeside;
            _allLease.IsPageVisible = _lease.IsPageVisible;
            _allLease.Value.RowsChanged += OnAllRowsChanged;
            _allLease.Value.PropertyChanged += OnAllChanged;
        }
        else if (value == PullRequestScope.Mine)
        {
            ReleaseAllActive();
        }

        OnPropertyChanged(nameof(AllLists));
        UpdateAbandonedLease();
        AfterRowsChanged(reload: false, refreshed: false);
    }

    partial void OnFilterChanged(PullRequestFilter value)
    {
        UpdateAbandonedLease();
        AfterRowsChanged(reload: false, refreshed: false);
    }

    // The abandoned list is read only while its tick is on and the page is shown: the lease is taken then (the scope's
    // list: mine or the project's) and given back otherwise. The shown group keeps its rows while the page is hidden, so
    // the selection stays; it is emptied only when the tick goes off.
    private void UpdateAbandonedLease()
    {
        var want = ShowsAbandoned && _lease.IsPageVisible;
        var wholeProject = IsAllActive;
        if (_abandonedLease is { } held && (!want || held.Value.WholeProject != wholeProject))
        {
            if (_awaitingAbandoned && ShowsAbandoned && held.Value.WholeProject == wholeProject)
            {
                // Hidden while waiting: the wait goes on once the page is shown again, with a read made then.
                StopAbandonedWait();
                _waitOnShow = true;
            }

            ReleaseAbandoned();
        }

        if (want && _abandonedLease is null)
        {
            _abandonedLease = AbandonedPullRequestLists.Acquire(_connection, _sync, wholeProject);
            _abandonedLease.IsBeside = IsBeside;
            _abandonedLease.IsPageVisible = true;
            _abandonedLease.Value.RowsChanged += OnAbandonedRowsChanged;
            _abandonedLease.Value.PropertyChanged += OnAbandonedChanged;
            if (_waitOnShow)
            {
                StartAbandonedWait(_abandonedLease.Value);
            }
        }

        OnPropertyChanged(nameof(AbandonedLists));
        OnPropertyChanged(nameof(AbandonedNote));
        OnPropertyChanged(nameof(AbandonedCue));
        OnPropertyChanged(nameof(AbandonedError));
    }

    private void ReleaseAbandoned()
    {
        if (_abandonedLease is not { } lease)
        {
            return;
        }

        lease.Value.RowsChanged -= OnAbandonedRowsChanged;
        lease.Value.PropertyChanged -= OnAbandonedChanged;
        _abandonedLease = null;
        lease.Dispose();
    }

    private void OnAbandonedRowsChanged(object? sender, EventArgs e) => AfterRowsChanged(reload: true, fromAbandonedList: true);

    private void StartAbandonedWait(AbandonedPullRequestLists abandoned)
    {
        _waitOnShow = false;
        _awaitingAbandoned = true;
        _ = EndAbandonedWaitAsync(abandoned.RefreshNowAsync(), ++_abandonedWait);
    }

    private void StopAbandonedWait()
    {
        _awaitingAbandoned = false;
        _waitOnShow = false;
        _abandonedWait++;
    }

    // The read the selection waits for has ended, fetched or failed (its own outcome, not the list's last error): the
    // selection is kept now, unless this wait was given up meanwhile.
    private async Task EndAbandonedWaitAsync(Task<bool> read, int wait)
    {
        await read;
        if (wait != _abandonedWait || !_awaitingAbandoned)
        {
            return;
        }

        _awaitingAbandoned = false;
        AfterRowsChanged(reload: true);
    }

    private void OnAbandonedChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(AbandonedNote));
        OnPropertyChanged(nameof(AbandonedCue));
        OnPropertyChanged(nameof(AbandonedError));
    }

    private void ReleaseAllActive()
    {
        if (_allLease is not { } lease)
        {
            return;
        }

        lease.Value.RowsChanged -= OnAllRowsChanged;
        lease.Value.PropertyChanged -= OnAllChanged;
        _allLease = null;
        lease.Dispose();
    }

    // The shown groups follow the scope's rows and the filter, updated in place by id (a refresh or a filter change
    // keeps the rows that stay, so their list items and the selection stay too). A selected pull request that a refresh
    // took out of every group that shows is kept (RowSelection.Kept), also when "Other" has it but is closed.
    private void ApplyFilter(bool refreshed)
    {
        var mine = IsMine;
        var needsMyReview = Matching(mine ? Lists.NeedsMyReview : []);
        var createdByMe = Matching(mine ? Lists.CreatedByMe : []);
        var other = Matching(mine && ShowOther ? Lists.Other : []);
        var allActive = Matching(mine ? [] : (IReadOnlyList<PullRequestRowViewModel>?)AllLists?.Rows ?? []);
        var abandonedRows = AbandonedRows(mine);
        _drafts.Mark([.. needsMyReview, .. createdByMe, .. other, .. allActive, .. abandonedRows]);
        IEnumerable<PullRequestRowViewModel> shown = [.. needsMyReview, .. createdByMe, .. IsOtherExpanded ? other : [], .. allActive, .. abandonedRows];

        // One just reactivated is waited for as it always was (_reactivated), not kept.
        var selection = Detail.Selection;
        selection.GoneReason = !mine && selection.Selected is { } read && Lists.Find(read.Id) is null ? RowSelection.NoLongerListed : RowSelection.NoLongerWaits;
        selection.Arrange(shown.Select(r => (object)r.Id), refreshed && (_reactivated is null || selection.Selected?.Id != _reactivated));
        selection.Fill(NeedsMyReview, needsMyReview);
        selection.Fill(CreatedByMe, createdByMe);
        selection.Fill(Other, other);
        selection.Fill(AllActive, allActive);
        selection.Fill(Abandoned, abandonedRows);

        OnPropertyChanged(nameof(NeedsMyReviewCount));
        OnPropertyChanged(nameof(CreatedByMeCount));
        OnPropertyChanged(nameof(IsNeedsMyReviewEmpty));
        OnPropertyChanged(nameof(IsCreatedByMeEmpty));
        OnPropertyChanged(nameof(NoMatchText));
        OnPropertyChanged(nameof(AllActiveCutText));
        OnPropertyChanged(nameof(IsAllActiveEmpty));
        OnPropertyChanged(nameof(AbandonedNote));
        OnPropertyChanged(nameof(AbandonedCue));
        OnPropertyChanged(nameof(AbandonedError));
    }

    private IReadOnlyList<PullRequestRowViewModel> AbandonedRows(bool mine)
    {
        if (!ShowsAbandoned)
        {
            return [];
        }
        else if (AbandonedLists is { } abandoned && abandoned.WholeProject == !mine)
        {
            // While the lists are out of step a pull request just abandoned may still be in an active list: it shows
            // there only, until that list drops it (one row per id, so j/k and the highlight meet it once).
            IEnumerable<PullRequestRowViewModel> active = mine
                ? Lists.NeedsMyReview.Concat(Lists.CreatedByMe).Concat(Lists.Other)
                : AllLists?.Rows ?? [];
            var activeIds = active.Select(r => r.Id).ToHashSet();
            return Matching(activeIds.Count == 0 ? abandoned.Rows : [.. abandoned.Rows.Where(r => !activeIds.Contains(r.Id))]);
        }

        // Not read while the page is hidden: the rows shown stay.
        return AbandonedLists is null ? [.. Abandoned.Where(r => !r.IsKept)] : [];
    }

    private IReadOnlyList<PullRequestRowViewModel> Matching(IReadOnlyList<PullRequestRowViewModel> rows)
    {
        var filter = Filter;
        return !filter.Narrows ? rows : [.. rows.Where(r => PullRequestFilterRules.Matches(filter, r))];
    }

    // The latest read of the list the selected row is shown from.
    private PullRequestList? ListRead() => Detail.Selection.Selected switch
    {
        null => null,
        { } row when Abandoned.Contains(row) => AbandonedLists?.Source.Value,
        { } row when AllActive.Contains(row) => AllLists?.Source.Value,
        { } row when CreatedByMe.Contains(row) => Lists.CreatedSource.Value,
        _ => Lists.ReviewingSource.Value,
    };

    private void OnKeptLeft(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(NeedsMyReviewCount));
        OnPropertyChanged(nameof(CreatedByMeCount));
        OnPropertyChanged(nameof(IsNeedsMyReviewEmpty));
        OnPropertyChanged(nameof(IsCreatedByMeEmpty));
        OnPropertyChanged(nameof(NoMatchText));
    }

    // Once a whole refresh, a filter or a scope change is applied: the selection is kept (a row the filter now hides
    // gives way to the first row shown), and after a refresh the selected row's outdated data loads again.
    private void AfterRowsChanged(bool reload, bool fromActiveList = false, bool fromAbandonedList = false, bool refreshed = true)
    {
        var wasKept = Detail.Selection.Kept is not null;
        ApplyFilter(refreshed);

        if (_reactivated is { } back && Detail.Selection.Selected is { } shown && shown.Id == back)
        {
            // In Other, which is folded: opened, so the selection stays on it (which keeps the selection itself).
            if (!IsOtherExpanded && IsMine && Other.Any(r => r.Id == back))
            {
                IsOtherExpanded = true;
            }
            else if (!VisibleRows().Any(r => r.Id == back))
            {
                RowsChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
        }

        // Waiting (see _awaitingAbandoned): an answer of the abandoned list that is not the awaited read, or another
        // active refresh that still leaves the pull request out, keeps the wait; anything else gives it up.
        var waiting = _awaitingAbandoned || _waitOnShow;
        if ((fromActiveList || (waiting && fromAbandonedList)) && ShowsAbandoned
            && Detail.Selection.Selected is { Group: not PullRequestGroup.Abandoned } selected
            && (Detail.Selection.Kept is null ? !VisibleRows().Any(r => r.Id == selected.Id) : waiting || !wasKept))
        {
            if (!waiting)
            {
                if (AbandonedLists is { } abandoned)
                {
                    StartAbandonedWait(abandoned);
                }
                else
                {
                    _waitOnShow = true;
                }
            }

            RowsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        StopAbandonedWait();

        // Switched to All active before its first answer: the selection waits for the rows, so the pull request shown
        // stays selected when it is among them (found by id) instead of giving way to the first row of an empty list.
        if (!IsAllActive || AllLists is not { Rows.Count: 0, Source.LastUpdated: null })
        {
            Detail.Selection.Keep();
        }
        if (reload)
        {
            Detail.ReloadOutdated();
        }

        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnAllRowsChanged(object? sender, EventArgs e) => AfterRowsChanged(reload: true, fromActiveList: true);

    private void OnReactivationRequested(object? sender, int id) => _ = FollowReactivationAsync(id);

    // Another row selected while a reactivated pull request is followed: it is not held any more.
    private void OnSelectionMoved(object? sender, EventArgs e)
    {
        if (Detail.Selection.Selected?.Id != _reactivated)
        {
            _reactivated = null;
        }
    }

    // Reads the active and the abandoned lists held again; once all have answered (or failed), the selection is kept as
    // after any refresh.
    private async Task FollowReactivationAsync(int id)
    {
        var wait = ++_reactivationWait;
        _reactivated = id;
        StopAbandonedWait();
        List<Task> reads = [Lists.CreatedSource.RefreshNowAsync(), Lists.ReviewingSource.RefreshNowAsync()];
        if (AllPullRequestLists.Peek(_connection) is { } all)
        {
            reads.Add(all.Source.RefreshNowAsync());
        }

        if (AbandonedLists is { } abandoned)
        {
            reads.Add(abandoned.RefreshNowAsync());
        }

        try
        {
            await Task.WhenAll(reads);
        }
        finally
        {
            // Also when a read threw or was cancelled: the selection is never left held.
            if (wait == _reactivationWait)
            {
                _reactivated = null;
                AfterRowsChanged(reload: true);
            }
        }
    }

    private void OnAllActiveRefreshRequested(object? sender, EventArgs e) => AllLists?.RefreshNow();

    private void OnAllChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(AllActiveCutText));
        OnPropertyChanged(nameof(IsAllActiveEmpty));
        Detail.Top.RefreshRead();
    }

    partial void OnIsOtherExpandedChanged(bool value)
    {
        if (value)
        {
            // A kept pull request that "Other" has is there now, once.
            ApplyFilter(refreshed: true);
        }

        Detail.Selection.Keep();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    // Once a whole refresh is applied: a row that moved between groups is still the same pull request.
    private void OnListRowsChanged(object? sender, EventArgs e) => AfterRowsChanged(reload: IsMine, fromActiveList: IsMine);

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(NeedsMyReviewCount));
        OnPropertyChanged(nameof(CreatedByMeCount));
        OnPropertyChanged(nameof(IsNeedsMyReviewEmpty));
        OnPropertyChanged(nameof(IsCreatedByMeEmpty));
        Detail.Top.RefreshRead();
    }
}
