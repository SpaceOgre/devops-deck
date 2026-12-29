using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Lists;

/// <summary>All active as it was read: its rows, newest first, and whether there are more than were read.</summary>
public sealed record AllPullRequests(IReadOnlyList<PullRequestRow> Rows, bool IsCut);

/// <summary>
/// The lists of the My work and Pull requests places, which share them. Read when a place is shown and they are older than
/// <see cref="Load{T}.FreshFor"/>, and when pulled down; never in the background. What was read last is shown meanwhile.
/// </summary>
public sealed class PhoneLists
{
    private readonly ActiveConnection _connection;
    private readonly ISnapshotStore _store;
    private readonly WorkItemStatesCache _states;
    private readonly TimeProvider _time;
    private readonly Dictionary<object, Task<bool>> _reading = [];
    private readonly Dictionary<int, PullRequestSnapshot> _snapshots = [];

    // Those of All active, which are read without their checks: they never take the place of one read with them.
    private readonly Dictionary<int, PullRequestSnapshot> _others = [];
    private readonly PullChoices _choices;

    internal PhoneLists(ActiveConnection connection, ISnapshotStore store, TimeProvider time, PullChoices choices)
    {
        _connection = connection;
        _store = store;
        _time = time;
        _choices = choices;
        _states = WorkItemStatesCache.For(connection, store, time);
        ToReview = new(ReadSubject.PullRequests, time);
        Created = new(ReadSubject.PullRequests, time);
        WorkItems = new(ReadSubject.WorkItems, time);
        AllActive = new(ReadSubject.PullRequests, time);
        AllActive.Changed += () => Changed?.Invoke();
        ToReview.Changed += () => Changed?.Invoke();
        Created.Changed += () => Changed?.Invoke();
        WorkItems.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>The types' states and colours, one for the whole session: a type is read once.</summary>
    internal WorkItemStatesCache States => _states;

    /// <summary>Pull requests that wait for my review.</summary>
    public Load<IReadOnlyList<PullRequestRow>> ToReview { get; }

    /// <summary>Pull requests I opened.</summary>
    public Load<IReadOnlyList<PullRequestRow>> Created { get; }

    /// <summary>My work items of the relevant sprints that are not done.</summary>
    public Load<IReadOnlyList<WorkItemRow>> WorkItems { get; }

    /// <summary>Every active pull request of the project: read only when its tab is shown, and never stored.</summary>
    public Load<AllPullRequests> AllActive { get; }

    /// <summary>The tab of the Pull requests place that is shown; kept as the filter is.</summary>
    public PullTab Tab => _choices.TabOf(_connection.ProjectId);

    /// <summary>What the Pull requests place is filtered by; kept while the app runs, per project.</summary>
    public PullFilter Filter => _choices.FilterOf(_connection.ProjectId);

    public void Show(PullTab tab)
    {
        _choices.Keep(_connection.ProjectId, tab);
        Changed?.Invoke();
    }

    /// <summary>Filters what was read; nothing is asked for.</summary>
    public void Show(PullFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _choices.Keep(_connection.ProjectId, filter);
        Changed?.Invoke();
    }

    /// <summary>The rows the filter leaves. One from an earlier read, as the phone stored it, says too little: it is left out.</summary>
    public IReadOnlyList<PullRequestRow> Filtered(IReadOnlyList<PullRequestRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var filter = Filter;
        return filter.IsEmpty ? rows : [.. rows.Where(r => r.Facts is { } facts && filter.Matches(facts))];
    }

    /// <summary>How many rows of the tab the filter could not look at.</summary>
    public int NotFiltered => Filter.IsEmpty ? 0 : TabRows?.Count(r => r.Facts is null) ?? 0;

    /// <summary>How many the filter leaves of the tab; null while it is not read.</summary>
    public int? Left => TabRows is { } rows ? Filtered(rows).Count : null;

    /// <summary>What was read for the tab, for the filter's choices.</summary>
    public IReadOnlyList<PullRequestSnapshot> ReadForTab => [.. (TabRows ?? []).Select(r => r.Facts).OfType<PullRequestSnapshot>()];

    private IReadOnlyList<PullRequestRow>? TabRows => Tab switch
    {
        PullTab.Mine => ToReview.Value is null && Created.Value is null ? null : [.. (ToReview.Value ?? []).Concat(Created.Value ?? [])],
        PullTab.AllActive => AllActive.Value?.Rows,
    };

    /// <summary>Shows what the phone kept from before, until something is read.</summary>
    public async Task ShowStoredAsync()
    {
        await ShowAsync(ToReview, "to-review", RowsJsonContext.Default.IReadOnlyListPullRequestRow);
        await ShowAsync(Created, "created", RowsJsonContext.Default.IReadOnlyListPullRequestRow);
        await ShowAsync(WorkItems, "my-work-items", RowsJsonContext.Default.IReadOnlyListWorkItemRow);
    }

    /// <summary>
    /// Reads the lists <paramref name="place"/> shows: all of them when <paramref name="pulled"/>, else those not fresh, and on
    /// Pull requests also those of an earlier read, which the filter cannot look at.
    /// </summary>
    public async Task RefreshAsync(Place place, bool pulled)
    {
        var wanted = new List<Task<bool>>();
        if (place == Place.PullRequests && Tab == PullTab.AllActive)
        {
            wanted.Add(ReadAllAsync(pulled));
        }
        else if (place is Place.MyWork or Place.PullRequests)
        {
            var isFiltering = place == Place.PullRequests;
            wanted.Add(ReadAsync<IReadOnlyList<PullRequestRow>>(ToReview, "to-review", RowsJsonContext.Default.IReadOnlyListPullRequestRow, pulled || isFiltering && LacksFacts(ToReview), async ct =>
                Rows((await LoadPullRequests.ReviewingAsync(_connection, ct)).Items.Where(p => p.Group == PullRequestGroup.NeedsMyReview))));
            wanted.Add(ReadAsync<IReadOnlyList<PullRequestRow>>(Created, "created", RowsJsonContext.Default.IReadOnlyListPullRequestRow, pulled || isFiltering && LacksFacts(Created), async ct =>
                Rows((await LoadPullRequests.CreatedByMeAsync(_connection, ct)).Items)));
        }

        if (place == Place.MyWork)
        {
            wanted.Add(ReadAsync(WorkItems, "my-work-items", RowsJsonContext.Default.IReadOnlyListWorkItemRow, pulled, async ct =>
                WorkItemRow.Mine(await LoadWorkItems.RunAsync(_connection, _states, _time, ct))));
        }

        // One was read now, so the token is accepted: another's 401 at the same time is a scope it does not have.
        if ((await Task.WhenAll(wanted)).Contains(true))
        {
            ToReview.TokenWorks();
            Created.TokenWorks();
            WorkItems.TokenWorks();
            AllActive.TokenWorks();
        }
    }

    /// <summary>What went wrong with the lists <paramref name="place"/> shows (the worst first), if anything.</summary>
    public Trouble? TroubleOf(Place place) => Shown(place)
        .Select(l => l.Trouble)
        .Where(t => t is not null)
        .OrderBy(t => t!.Kind switch
        {
            TroubleKind.TokenRefused => 0,
            TroubleKind.NoNetwork => 1,
            TroubleKind.AskedToWait => 2,
            TroubleKind.MissingScope or TroubleKind.CannotBeRead or TroubleKind.Other => 3,
        })
        .FirstOrDefault();

    /// <summary>When the oldest list of <paramref name="place"/> was read; null while one never was.</summary>
    public DateTimeOffset? ReadAt(Place place)
    {
        var all = Shown(place).Select(l => l.ReadAt).ToList();
        return all.Contains(null) ? null : all.Min();
    }

    /// <summary>The line under the title of <paramref name="place"/>.</summary>
    public PlaceLine Line(Place place) => new(null, ReadAt(place) is null && !IsReading(place) && TroubleOf(place) is not null
        ? "Not everything was read"
        : PlaceLine.ReadText(ReadAt(place), IsReading(place), _time));

    public bool IsReading(Place place) => Shown(place).Any(l => l.IsReading);

    public bool IsSlow(Place place) => Shown(place).Any(l => l.IsSlow);

    /// <summary>A pull request as a list read it in this run, for its page's header and a mention; else null.</summary>
    internal PullRequestSnapshot? Find(int id) => _snapshots.GetValueOrDefault(id) ?? _others.GetValueOrDefault(id);

    /// <summary>A pull request of mine that is open, as the list of now has it, and when that was read; else null.</summary>
    internal (PullRequestSnapshot Pull, DateTimeOffset ReadAt)? OpenNow(int id) =>
        Created is { Trouble: null, Value: { } rows, ReadAt: { } at } && rows.Any(r => r.Id == id) && Find(id) is { } pull ? (pull, at) : null;

    /// <summary>A pull request's row, also one the phone kept from before.</summary>
    public PullRequestRow? Row(int id) => (ToReview.Value ?? []).Concat(Created.Value ?? []).Concat(AllActive.Value?.Rows ?? []).FirstOrDefault(r => r.Id == id);

    /// <summary>The state of a work item was changed: to what, or null when that is not known.</summary>
    internal void Outdate(ChangedState? now) => WorkItems.Outdate(now is null ? null : now.InMine);

    /// <summary>I voted on a pull request, or may have: which list it is in can be another now.</summary>
    internal void OutdatePullRequests()
    {
        ToReview.Outdate(null);
        Created.Outdate(null);
        AllActive.Outdate(null);
    }

    internal void Stop()
    {
        ToReview.Stop();
        Created.Stop();
        WorkItems.Stop();
        AllActive.Stop();
    }

    private IEnumerable<(Trouble? Trouble, DateTimeOffset? ReadAt, bool IsReading, bool IsSlow)> Shown(Place place)
    {
        if (place == Place.PullRequests && Tab == PullTab.AllActive)
        {
            yield return (AllActive.Trouble, AllActive.ReadAt, AllActive.IsReading, AllActive.IsSlow);
            yield break;
        }

        yield return (ToReview.Trouble, ToReview.ReadAt, ToReview.IsReading, ToReview.IsSlow);
        yield return (Created.Trouble, Created.ReadAt, Created.IsReading, Created.IsSlow);
        if (place == Place.MyWork)
        {
            yield return (WorkItems.Trouble, WorkItems.ReadAt, WorkItems.IsReading, WorkItems.IsSlow);
        }
    }

    // Rows as stored, which a change of project within their freshness would else keep for minutes. Not after a failure:
    // then the list's own rule says when to try again.
    private static bool LacksFacts(Load<IReadOnlyList<PullRequestRow>> list) =>
        list.Trouble is null && list.Value?.Any(r => r.Facts is null) == true;

    private List<PullRequestRow> Rows(IEnumerable<PullRequestSnapshot> read)
    {
        var rows = new List<PullRequestRow>();
        foreach (var pr in read)
        {
            _snapshots[pr.Id] = pr;
            rows.Add(PullRequestRow.Of(pr));
        }

        return rows;
    }

    // As the desktop reads it, and only in memory: it is everyone's.
    private Task<bool> ReadAllAsync(bool pulled)
    {
        if (_reading.TryGetValue(AllActive, out var running) && !running.IsCompleted)
        {
            return running;
        }

        return pulled || AllActive.IsDue ? _reading[AllActive] = AllActive.RunAsync(async ct =>
        {
            var list = await LoadPullRequests.AllActiveAsync(_connection, ct);
            var rows = new List<PullRequestRow>();
            foreach (var pr in list.Items)
            {
                _others[pr.Id] = pr;
                rows.Add(PullRequestRow.Of(pr));
            }

            return new AllPullRequests(rows, list.MayHaveMore);
        }) : Task.FromResult(false);
    }

    private async Task ShowAsync<T>(Load<T> list, string key, JsonTypeInfo<T> type)
        where T : class
    {
        if (await _store.GetAsync(_connection.CacheKey, KeyOf(key), type) is { } stored)
        {
            list.Show(stored.Value, stored.FetchedAt);
        }
    }

    /// <returns>Whether it was read now.</returns>
    private Task<bool> ReadAsync<T>(Load<T> list, string key, JsonTypeInfo<T> type, bool pulled, Func<CancellationToken, Task<T>> read)
        where T : class
    {
        // One read at a time: a pull while it runs waits for the same one.
        if (_reading.TryGetValue(list, out var running) && !running.IsCompleted)
        {
            return running;
        }

        return pulled || list.IsDueOrStored ? _reading[list] = RunAsync() : Task.FromResult(false);

        async Task<bool> RunAsync()
        {
            // A read that was stopped (disconnected, another project) must not write what is there from before.
            if (!await list.RunAsync(read) || list is not { Value: { } value, ReadAt: { } at })
            {
                return false;
            }

            await _store.SetAsync(_connection.CacheKey, KeyOf(key), value, at, type);
            return true;
        }
    }

    private string KeyOf(string list) => $"phone/{list}/{_connection.ProjectId:N}/{_connection.TeamId:N}";
}
