using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// The merge queue's groups and the selected pull request. It leases <see cref="MergeQueueLists"/> only while the page is
/// shown (<see cref="IsPageVisible"/>): hidden, it reads nothing and keeps its rows; shown again, the cached queue shows at
/// once and a refresh follows. It is the detail pane's host (<see cref="IPullRequestDetailHost"/>): an action on the
/// selected pull request refreshes the queue. It says what it covers (<see cref="ScopeText"/>), keeps a queue that held
/// something earlier as an empty group (<see cref="MergeQueueKnownQueues"/>), shows all queues or the one chosen
/// (<see cref="SelectedQueue"/>, saved per project), and filters the rows by <see cref="FilterText"/>; neither reads
/// anything.
/// </summary>
public sealed partial class MergeQueuePanel : ObservableObject, IPullRequestDetailHost, IDisposable
{
    private readonly SyncEngine _sync;
    private readonly IItemOpener? _opener;
    private readonly RowCache<int, MergeQueueRowViewModel> _rows = new();
    private readonly SettingsStore _settings;
    private readonly string _projectKey;
    private readonly MergeQueueKnownQueues _known;
    private readonly DraftMarks _drafts;
    private ConnectionShared<MergeQueueLists>.Lease? _lease;
    private int _queued;
    private int _hiddenQueued;
    private int _hiddenQueues;
    private bool _applying;

    // The pull request the user picked (a click, j/k, select-pull-request), kept through a filter or a queue choice that
    // hides it: while hidden the selection is empty (nothing loads), and it is selected again once it shows. Null until
    // the user picks, and once it leaves the queue: then the first row is chosen, as before.
    private int? _pickId;
    private bool _arranging;

    /// <param name="connection">The connection (its profile has a merge queue).</param>
    /// <param name="services">The app's services.</param>
    /// <param name="opener">Opens the detail pane's links beside (the window's navigator); null: in the browser.</param>
    public MergeQueuePanel(ActiveConnection connection, AppServices services, IItemOpener? opener = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _sync = services.Sync;
        _opener = opener;
        _settings = services.Settings;
        _projectKey = HiddenPipelines.KeyOf(connection.CacheKey, connection.ProjectId);
        _known = MergeQueueKnownQueues.For(connection);
        _drafts = new DraftMarks(services.CommentDrafts.For(connection.CacheKey), connection);
        Detail = new MergeQueueDetailViewModel(this, connection, services, VisibleRows);
        Detail.Selection.SelectionChanged += OnSelectionChanged;
        Detail.Selection.KeptLeft += OnKeptLeft;
        Detail.Selection.ReadKeptWith(
            services.Sync.Visibility,
            () => Lists?.Source.Value,
            async (row, ct) =>
            {
                var show = await KeptPullRequest.ReadByIdAsync(Connection, row.PullRequest, Detail.PullRequest, ct);
                return () =>
                {
                    var reason = show(Now);
                    Detail.Changed();
                    return reason;
                };
            },
            row => KeptPullRequest.IsFinal(row.PullRequest));

        // The queue chosen last in this project; it counts as known, so it shows (empty) before the queue is read.
        Queues.Add(new MergeQueueChoice(null));
        if (_settings.Current.MergeQueueOptions.ChosenIn(_projectKey) is { } chosen)
        {
            var name = new MergeQueueName(chosen.Repository, chosen.Branch);
            _known.AddChosen(name);
            Queues.Add(new MergeQueueChoice(name));
            _selectedQueue = Queues[1];
        }
        else
        {
            _selectedQueue = Queues[0];
        }

        UpdateChoices(MergeQueueRules.Groups([], _known.All));
    }

    /// <summary>All queues, then each known queue, each with its count; the page shows the selected one.</summary>
    public ObservableCollection<MergeQueueChoice> Queues { get; } = [];

    /// <summary>The queue shown (All queues: every one); saved per project when the user chooses.</summary>
    public MergeQueueChoice SelectedQueue
    {
        get => _selectedQueue;
        set
        {
            // A ComboBox writes null, or another item, while its items move (UpdateChoices): the choice stays, and is
            // announced again once the rebuild is done, so the box shows it.
            if (_applying || value is null || ReferenceEquals(value, _selectedQueue) || !Queues.Contains(value))
            {
                return;
            }

            _selectedQueue = value;
            OnPropertyChanged();
            _settings.Update(s => s with { MergeQueue = s.MergeQueueOptions.WithChosen(_projectKey, value.Name?.Repository, value.Name?.Branch) });
            Apply();
        }
    }

    private MergeQueueChoice _selectedQueue;

    /// <summary>
    /// Chooses the queue named <paramref name="key"/> (<c>orders-api → main</c>, or <c>orders-api -> main</c>, ignoring
    /// case; empty or "all": all queues); false for a queue not known.
    /// </summary>
    public bool ChooseQueue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        key = KeyOf(key);
        var choice = key.Length == 0 || string.Equals(key, "all", StringComparison.OrdinalIgnoreCase)
            ? Queues[0]
            : Queues.FirstOrDefault(q => string.Equals(q.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));
        if (choice is null)
        {
            return false;
        }

        SelectedQueue = choice;
        return true;
    }

    /// <summary>
    /// Forgets the empty queue named <paramref name="key"/> (it shows again once a pull request joins it); when it was the
    /// chosen one, all queues are shown and the saved choice goes. False for a queue that holds pull requests or is not known.
    /// </summary>
    public bool ForgetQueue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        key = KeyOf(key);
        var choice = Queues.Skip(1).FirstOrDefault(q => string.Equals(q.Key, key, StringComparison.OrdinalIgnoreCase));
        if (choice is null || choice.Count > 0)
        {
            return false;
        }

        _known.Forget(choice.Key);
        if (ReferenceEquals(_selectedQueue, choice))
        {
            SelectedQueue = Queues[0];
        }

        Apply();
        return true;
    }

    // A queue's name as typed ("orders-api -> main", "orders-api→main") as its key ("orders-api → main").
    private static string KeyOf(string typed) => string.Join(" → ", typed.Split(["->", "→"], 2, StringSplitOptions.TrimEntries));

    /// <summary>The filter: rows whose repository, branch, title, id or author hold every word (<see cref="MergeQueueRules.Matches"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    public partial string FilterText { get; set; } = string.Empty;

    public bool IsFiltered => !string.IsNullOrWhiteSpace(FilterText);

    partial void OnFilterTextChanged(string value) => Apply();

    /// <summary>Raised after a refresh changed the groups and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    public ActiveConnection Connection { get; }

    public MergeQueueDetailViewModel Detail { get; }

    /// <summary>The queues (one per repository and target branch), then the failed ones.</summary>
    public ObservableCollection<MergeQueueGroupViewModel> Groups { get; } = [];

    /// <summary>The queue's lists while the page is shown; null while hidden.</summary>
    public MergeQueueLists? Lists => _lease?.Value;

    /// <summary>Whether the page is shown: takes a lease on the queue's source, and lets it go when hidden.</summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = MergeQueueLists.Acquire(Connection, _sync);
                _lease.IsPageVisible = true;
                _lease.Value.RowsChanged += OnListsRowsChanged;
                _lease.Value.PropertyChanged += OnListsChanged;
                if (_lease.Value.HasValue)
                {
                    Apply();
                }

                Detail.Selection.IsShown = true;
            }
            else if (!value && _lease is { } lease)
            {
                lease.Value.RowsChanged -= OnListsRowsChanged;
                lease.Value.PropertyChanged -= OnListsChanged;
                _lease = null;
                lease.Dispose();
                Detail.Selection.IsShown = false;
            }

            OnPropertyChanged(nameof(Lists));
            OnListsChanged(this, new PropertyChangedEventArgs(null));
        }
    }

    public string Status => Lists?.Status ?? string.Empty;

    public string? Error => Lists?.Error;

    /// <summary>What the page covers, once read: the project, and how many pull requests were looked at and are queued.</summary>
    public string? ScopeText => Lists is { HasValue: true } lists
        ? MergeQueueRules.ScopeText(Connection.Project, _queued, lists.LookedAt, lists.MayHaveMore, lists.StaleSince)
        : null;

    /// <summary>The line when nothing is queued in any repository, once read.</summary>
    public string? EmptyText => _queued == 0 && Lists is { HasValue: true } lists
        ? MergeQueueRules.EmptyText(Connection.Project, Connection.Profile.MergeQueue?.IsJoinedByAutoComplete == true, lists.LookedAt, lists.MayHaveMore, lists.StaleSince)
        : null;

    /// <summary>Whether the line on a queue whose texts the profile does not describe shows, until <see cref="HideNotDescribed"/>.</summary>
    public bool IsNotDescribedShown => Connection.Profile.MergeQueue?.DescribesStatuses != true && !_known.IsNotDescribedHidden;

    /// <summary>Opens the help topic on describing the queue. The Help slice's own names, which a test compares.</summary>
    [RelayCommand]
    public void OpenQueueHelp() => _opener?.OpenBeside(new ItemRef("help", "merge-queue"));

    /// <summary>Hides that line for as long as the connection lasts.</summary>
    [RelayCommand]
    public void HideNotDescribed()
    {
        _known.IsNotDescribedHidden = true;
        OnPropertyChanged(nameof(IsNotDescribedShown));
    }

    /// <summary>The line when the filter hides every pull request in the queues shown.</summary>
    public string? NoMatchText => IsFiltered && QueuedCount == 0 && _queued - _hiddenQueued > 0 ? MergeQueueRules.NoMatchText : null;

    /// <summary>The line when one queue is chosen and other queues hold pull requests.</summary>
    public string? HiddenText => MergeQueueRules.HiddenText(_hiddenQueued, _hiddenQueues);

    /// <summary>The line when the read stopped at its cap: pull requests past it are not looked at.</summary>
    public string? CutText => Lists?.MayHaveMore == true
        ? $"Only the newest {LoadPullRequests.MaxAllActive.ToString(CultureInfo.InvariantCulture)} active pull requests are looked at; the queue may hold older ones."
        : null;

    /// <summary>
    /// The line when some pull requests' reads failed: they keep their rows, with what is not known. Null when all were read.
    /// </summary>
    public string? NotReadText => Lists?.Items.Count(p => p.MergeQueue?.ReadFailed == true) is > 0 and var count
        ? count == 1
            ? "1 pull request in the queue could not be read in full: what is missing shows as not known."
            : $"{count.ToString(CultureInfo.InvariantCulture)} pull requests in the queue could not be read in full: what is missing shows as not known."
        : null;

    /// <summary>How many pull requests the page shows (the queue chosen, filtered).</summary>
    public int QueuedCount => Groups.Sum(g => g.Rows.Listed);

    /// <summary>How many pull requests are queued in all queues, whatever is shown.</summary>
    public int AllQueuedCount => _queued;

    public DateTimeOffset Now => _sync.Time.GetUtcNow();

    public IItemOpener? Opener => _opener;

    /// <summary>The rows in the order the page shows them, for j/k.</summary>
    public IReadOnlyList<MergeQueueRowViewModel> VisibleRows() => [.. Groups.SelectMany(g => g.Rows)];

    public PullRequestSnapshot? Find(int id) =>
        _rows.TryGetValue(id, out var row) && row.Entry is { } entry ? entry.PullRequest : PullRequestLists.Peek(Connection)?.Find(id);

    /// <summary>The queue's own read.</summary>
    public (DateTimeOffset? At, bool Failed) LastRead(PullRequestRowViewModel row) => (Lists?.Source.LastUpdated, Lists?.Error is not null);

    /// <summary>An action changed the selected pull request: the queue is read again.</summary>
    public void RefreshFor(PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Picked();
        PullRequestDetailReads.For(Connection, _sync.Time).Written(row.Id);
        Lists?.RefreshNow();
    }

    /// <summary>The selected pull request is the user's own from now on: they acted on it.</summary>
    internal void Picked()
    {
        if (Detail.Selection.Selected is { } row)
        {
            Detail.Selection.Claim();
            _pickId = row.Id;
            Detail.Selection.AutoSelect = false;
        }
    }

    [RelayCommand]
    public void Refresh() => Lists?.RefreshNow();

    /// <summary>Completes once the queue has been read (and applied) and the selection's own loads are done.</summary>
    public async Task WhenLoadedAsync()
    {
        if (Lists is { } lists)
        {
            await lists.WhenLoadedAsync();
        }

        await Detail.Selection.KeptRead.Loaded;
        await Detail.WhenLoadedAsync();
    }

    /// <summary>
    /// Applies the lists' items: the groups and rows updated in place by key, then the selection kept. After a read
    /// (<paramref name="refreshed"/>) a pull request of the user's own that left the queue stays in its place.
    /// </summary>
    public void Apply(bool refreshed = false)
    {
        if (Lists is not { } lists)
        {
            return;
        }

        var now = lists.Now;
        var entries = MergeQueueRules.Entries(lists.Items, Connection.Profile.MergeQueue?.PriorityLabel);
        _known.Add(entries.Select(e => MergeQueueName.Of(e.PullRequest)));
        var all = MergeQueueRules.Groups(entries, _known.All);
        UpdateChoices(all);
        _queued = entries.Count;
        var chosen = _selectedQueue.Name;
        var shown = chosen is null ? all : [.. all.Where(g => string.Equals(g.Key, chosen.Key, StringComparison.OrdinalIgnoreCase))];
        _hiddenQueued = _queued - shown.Sum(g => g.Entries.Count);
        Detail.Selection.Arrange(entries.Select(e => (object)e.PullRequest.Id), refreshed);
        var kept = Detail.Selection.Kept;
        var keptIn = kept is null ? null : Groups.FirstOrDefault(g => g.Rows.Contains(kept))?.Key;
        _hiddenQueues = all.Count(g => g.Entries.Count > 0 && !shown.Contains(g));
        var groups = IsFiltered
            ? [.. shown.Select(g => g with { Entries = [.. g.Entries.Where(e => MergeQueueRules.Matches(e, FilterText))] }).Where(g => g.Entries.Count > 0 || g.Key == keptIn)]
            : shown;
        // A row for every queued pull request, shown or not, updated only when a read gave it a new snapshot: choosing a
        // queue or filtering moves rows, and leaves the selected one's pane as it was loaded.
        var seen = new HashSet<int>();
        foreach (var entry in entries)
        {
            var id = entry.PullRequest.Id;
            seen.Add(id);
            var row = _rows.Get(id, i => new MergeQueueRowViewModel(i));

            // The entry is a record of the snapshot (the same object until a read) and value records (MergeQueueState,
            // MergeQueuePlace), so a filter or a choice gives an equal entry: only the age is shown as of now.
            if (row.Entry != entry)
            {
                row.Update(entry, now);
            }
            else
            {
                row.ShowAges(entry, now);
            }

            row.PullRequest.RecordFetch(lists.Source.LastUpdated);
        }

        _rows.Keep(kept is null ? seen : seen.Append(kept.Id));

        // A row whose queue changed (its target branch did) leaves its old group first, so no moment has it in two lists.
        var groupOf = groups.SelectMany(g => g.Entries.Select(e => (e.PullRequest.Id, g.Key))).ToDictionary(x => x.Id, x => x.Key);
        foreach (var group in Groups)
        {
            for (var i = group.Rows.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(group.Rows[i], kept) && (!groupOf.TryGetValue(group.Rows[i].Id, out var key) || key != group.Key))
                {
                    group.Rows.RemoveAt(i);
                }
            }
        }

        KeyedListDiffer.Apply(
            Groups,
            groups,
            g => g.Key,
            g => g.Key,
            g => Fill(new MergeQueueGroupViewModel(g.Key, Detail.Selection, key => ForgetQueue(key)), g),
            (vm, g) => Fill(vm, g));
        for (var i = 0; i < Groups.Count; i++)
        {
            Groups[i].HasGapAbove = i > 0;
        }

        _drafts.Mark(Groups.SelectMany(g => g.Rows).Select(r => r.PullRequest));
        KeepSelection(seen);
        Detail.PullRequest.ReloadOutdated();
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(NoMatchText));
        OnPropertyChanged(nameof(HiddenText));
        OnPropertyChanged(nameof(CutText));
        OnPropertyChanged(nameof(NotReadText));
        OnPropertyChanged(nameof(QueuedCount));
        OnPropertyChanged(nameof(AllQueuedCount));
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The line in the detail pane while the user's pick is hidden by the filter or the queue shown: <c>!4842 is not in the
    /// list as filtered or as the queue chosen shows it; it is selected again once it shows.</c>; null otherwise.
    /// </summary>
    public string? HiddenPickText => _pickId is { } id && Detail.Selection.Selected is null
        ? $"!{id.ToString(CultureInfo.InvariantCulture)} is not in the list as filtered or as the queue chosen shows it; it is selected again once it shows."
        : null;

    // After the rows changed: the user's pick stays theirs. Shown, it is selected (again); hidden, nothing is selected and
    // nothing loads; gone from the queue (not in seen), it is forgotten and the first row is chosen as before.
    private void KeepSelection(HashSet<int> queued)
    {
        var selection = Detail.Selection;
        _arranging = true;
        try
        {
            if (_pickId is { } id && !queued.Contains(id) && selection.Kept is null)
            {
                _pickId = null;
            }

            if (_pickId is { } pick)
            {
                var row = VisibleRows().FirstOrDefault(r => r.Id == pick);
                selection.AutoSelect = false;
                if (row is not null && !ReferenceEquals(selection.Selected, row))
                {
                    selection.Selected = row;
                }

                selection.Keep();
            }
            else
            {
                selection.AutoSelect = true;
            }
        }
        finally
        {
            _arranging = false;
        }

        OnPropertyChanged(nameof(HiddenPickText));
    }

    // A selection the user made (a click, j/k, an action) is their pick; one Apply makes is not.
    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (!_arranging && Detail.Selection.Selected is { } row)
        {
            _pickId = row.Id;
            Detail.Selection.AutoSelect = false;
        }

        OnPropertyChanged(nameof(HiddenPickText));
    }

    // The choices: All queues, then every known queue in the groups' order, each with its count; updated in place, so the
    // selected one stays the same object.
    private void UpdateChoices(IReadOnlyList<MergeQueueGroup> all)
    {
        _applying = true;
        try
        {
            Queues[0].SetCount(all.Sum(g => g.Entries.Count));
            for (var i = 0; i < all.Count; i++)
            {
                var group = all[i];
                var at = -1;
                for (var j = 1; j < Queues.Count; j++)
                {
                    if (string.Equals(Queues[j].Key, group.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        at = j;
                        break;
                    }
                }

                if (at < 0)
                {
                    Queues.Insert(i + 1, new MergeQueueChoice(group.Name));
                    at = i + 1;
                }
                else if (at != i + 1)
                {
                    Queues.Move(at, i + 1);
                    at = i + 1;
                }

                Queues[at].SetCount(group.Entries.Count);
            }

            // A forgotten queue's choice goes (never the one shown: forgetting it shows all queues first).
            while (Queues.Count > all.Count + 1 && !ReferenceEquals(Queues[^1], _selectedQueue))
            {
                Queues.RemoveAt(Queues.Count - 1);
            }
        }
        finally
        {
            _applying = false;
        }

        OnPropertyChanged(nameof(SelectedQueue));
    }

    public void Dispose()
    {
        Detail.Selection.SelectionChanged -= OnSelectionChanged;
        Detail.Selection.KeptLeft -= OnKeptLeft;
        _drafts.Dispose();
        IsPageVisible = false;
        Detail.Dispose();
    }

    private MergeQueueGroupViewModel Fill(MergeQueueGroupViewModel vm, MergeQueueGroup group)
    {
        vm.Title = group.Title;
        Detail.Selection.Fill(vm.Rows, [.. group.Entries.Select(e => _rows[e.PullRequest.Id])]);
        vm.Count = vm.Rows.Listed.ToString(CultureInfo.InvariantCulture);
        vm.IsEmpty = vm.Rows.Count == 0;
        vm.EmptyText = _known.WasSeen(group.Key) ? MergeQueueRules.QueueEmptyText : MergeQueueRules.QueueNotSeenText;
        return vm;
    }

    private void OnListsRowsChanged(object? sender, EventArgs e) => Apply(refreshed: true);

    // The queue it was in may be empty now: its line shows, and a filter leaves it out.
    private void OnKeptLeft(object? sender, EventArgs e)
    {
        foreach (var group in Groups.Where(g => g.Rows.Count == 0).ToList())
        {
            group.IsEmpty = true;
            if (IsFiltered)
            {
                _ = Groups.Remove(group);
            }
        }
    }

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(CutText));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(ScopeText));
        Detail.PullRequest.Top.RefreshRead();
    }
}
