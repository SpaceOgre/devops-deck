using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.Phone.Lists;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>
/// What My work has of the pipelines: the approvals that wait for me and my runs that failed. They are apart from
/// <see cref="PhoneLists"/>, so a token that does not read them changes nothing of the lists. Two requests when nothing is
/// new; what a list needs beside them is read once for each approval and run.
/// </summary>
/// <remarks>
/// A list that was refused twice in a row is left out: My work does not ask for it again until the Pipelines place was read,
/// which the person opens or pulls down.
/// </remarks>
public sealed class MyRuns
{
    /// <summary>The most failed runs My work shows; the Pipelines place has the others.</summary>
    public const int MaxFailed = 10;

    private const int RefusalsToLeaveOut = 2;

    private readonly ActiveConnection _connection;
    private readonly PhoneLists _lists;
    private readonly PipelinesPage _page;
    private readonly AnsweredApprovals _answered;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly Dictionary<object, int> _refusals = [];
    private ApprovalList? _approvals;
    private PipelineRunList? _failed;
    private DateTimeOffset _refusedAt = DateTimeOffset.MaxValue;
    private Task? _reading;
    private bool _isStopped;

    internal MyRuns(ActiveConnection connection, PhoneLists lists, PipelinesPage page, AnsweredApprovals answered, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection;
        _lists = lists;
        _page = page;
        _answered = answered;
        _store = store;
        _time = time;
        Approvals = new(ReadSubject.Approvals, time);
        Failed = new(ReadSubject.Runs, time);
        Approvals.Changed += () => Changed?.Invoke();
        Failed.Changed += () => Changed?.Invoke();
        page.Changed += OnPageChanged;
    }

    public event Action? Changed;

    /// <summary>The approvals that wait for me, the longest waiting first.</summary>
    public Load<IReadOnlyList<ApprovalRow>> Approvals { get; }

    /// <summary>My runs that failed in the last days and that no newer run replaced, the last first.</summary>
    public Load<IReadOnlyList<RunRow>> Failed { get; }

    /// <summary>The failed runs are about to be read: their read starts when the pull requests are.</summary>
    internal bool WaitsToReadFailed { get; private set; }

    /// <summary>What was read, also from before; nothing of what may not be read any more, and none that was answered here since the app started.</summary>
    public IReadOnlyList<ApprovalRow> ShownApprovals => IsRefusal(Approvals) ? [] : [.. (Approvals.Value ?? []).Where(a => !_answered.IsAnswered(a.Id))];

    /// <summary>What was read, also from before; nothing of what may not be read any more.</summary>
    public IReadOnlyList<RunRow> ShownFailed => IsRefusal(Failed) ? [] : Failed.Value ?? [];

    /// <summary>
    /// One quiet line when My work cannot know whether an approval waits or a run failed; else null. Without a network, and
    /// with a token that is refused altogether, the banner over the lists says it.
    /// </summary>
    public string? Missing
    {
        get
        {
            var (approvals, runs) = (Approvals.Trouble, Failed.Trouble);
            var words = (approvals, runs) switch
            {
                (null, null) => null,
                (not null, not null) => "Approvals and failed runs",
                (not null, null) => "Approvals",
                _ => "Failed runs",
            };
            var trouble = approvals ?? runs;
            return words is null || trouble!.Kind is TroubleKind.NoNetwork or TroubleKind.TokenRefused || _lists.TroubleOf(Place.MyWork)?.Kind == TroubleKind.TokenRefused ? null
                : trouble.Kind == TroubleKind.MissingScope ? $"{words} are not shown: this token does not read them. Pipelines says more."
                : $"{words} could not be read. Pull down to try again.";
        }
    }

    /// <summary>From when the approvals shown are, when the last read of them failed; else null.</summary>
    public string? ApprovalsFrom => From(Approvals, ShownApprovals.Count);

    /// <summary>From when the failed runs shown are, when the last read of them failed; else null.</summary>
    public string? FailedFrom => From(Failed, ShownFailed.Count);

    /// <summary>Said when more approvals wait in the project than are read, so one of mine may not be here; else null.</summary>
    public string? ApprovalsCut => _approvals is { ListCapped: true } && !IsRefusal(Approvals)
        ? $"Only {ApprovalRules.ListTop} pending approvals of the project are read. Others may wait for you." : null;

    /// <summary>The token, or the person, may not read runs, as far as is known.</summary>
    internal bool IsRefused => IsRefusal(Failed);

    public async Task ShowStoredAsync()
    {
        if (await _store.GetAsync(_connection.CacheKey, KeyOf("approvals"), RunRowsJsonContext.Default.IReadOnlyListApprovalRow) is { } approvals)
        {
            Approvals.Show(approvals.Value, approvals.FetchedAt);
        }

        if (await _store.GetAsync(_connection.CacheKey, KeyOf("failed-runs"), RunRowsJsonContext.Default.IReadOnlyListRunRow) is { } failed)
        {
            Failed.Show(failed.Value, failed.FetchedAt);
        }
    }

    /// <summary>A failed run as it was read in this run of the app; else null.</summary>
    internal PipelineRunSnapshot? Find(int id) => _failed?.Runs.FirstOrDefault(r => r.Id == id);

    /// <summary>A run's page read which approvals wait: one that no longer does is not shown here either.</summary>
    internal void Settle(PendingApprovals pending)
    {
        if (!pending.ListCapped && Approvals is { IsReading: false, Trouble: null, Value: { } rows, ReadAt: { } at } && rows.Any(a => !pending.Mine.ContainsKey(a.Id)))
        {
            // Still as old as it was: a new one is not known from this.
            Approvals.Take([.. rows.Where(a => pending.Mine.ContainsKey(a.Id))], at);
        }
    }

    /// <summary>An approval was answered here, or may have been: both lists are read again when they are shown next.</summary>
    /// <param name="answered">The one that Azure DevOps has the answer to; null when that is not known.</param>
    internal void Outdate(Guid? answered)
    {
        Approvals.Outdate(answered is { } id ? rows => [.. rows.Where(a => a.Id != id)] : null);
        Failed.Outdate(null);
        if (answered is not null && Approvals is { Value: { } left, ReadAt: { } at })
        {
            // The phone kept it: the next start would show it as one that waits.
            _ = _store.SetAsync(_connection.CacheKey, KeyOf("approvals"), left, at, RunRowsJsonContext.Default.IReadOnlyListApprovalRow);
        }
    }

    /// <summary>Reads both when they are due, or when <paramref name="pulled"/>.</summary>
    /// <param name="pulled">The person pulled the screen down.</param>
    /// <param name="lists">The pull requests' read of the same moment: my open ones need no request here.</param>
    internal Task RefreshAsync(bool pulled, Task lists)
    {
        if (_reading is { IsCompleted: false } running)
        {
            return running;
        }

        return _isStopped || !pulled && Stops() ? Task.CompletedTask : _reading = Task.WhenAll(ApprovalsAsync(), FailedAsync());

        Task ApprovalsAsync() => ReadAsync(Approvals, "approvals", RunRowsJsonContext.Default.IReadOnlyListApprovalRow, pulled, async ct =>
        {
            var read = await LoadApprovals.MineToSeeAsync(_connection, _approvals, ct);
            ct.ThrowIfCancellationRequested();
            _approvals = read;
            return [.. read.Approvals.Select(ApprovalRow.Of)];
        });

        async Task FailedAsync()
        {
            // It waits for the pull requests, and is being read from here on: else nothing is, for a moment.
            WaitsToReadFailed = Reads(Failed, pulled);
            await lists;
            WaitsToReadFailed = false;
            await ReadAsync(Failed, "failed-runs", RunRowsJsonContext.Default.IReadOnlyListRunRow, pulled, async ct =>
            {
                var read = await LoadPipelineRuns.FailedAsync(_connection, _failed, _page.Read, _lists.OpenNow, MaxFailed, _time, ct);
                ct.ThrowIfCancellationRequested();
                _failed = read;
                var me = (await _connection.GetUserIdAsync(ct)).ToString("D");
                return [.. read.Runs.Select(r => RunRow.Of(r, me))];
            });
        }
    }

    internal void Stop()
    {
        _isStopped = true;
        _page.Changed -= OnPageChanged;
        Approvals.Stop();
        Failed.Stop();
    }

    private static bool IsRefusal<T>(Load<T> list)
        where T : class => list.Trouble is { Kind: TroubleKind.MissingScope };

    private string? From<T>(Load<T> list, int shown)
        where T : class => shown > 0 && list is { Trouble: not null, ReadAt: { } at } ? $"From {Trouble.Clock(at, _time)}" : null;

    // Whoever was told to wait, or that the token is refused: it is about these too.
    private bool Stops() =>
        new[] { _lists.TroubleOf(Place.MyWork), Approvals.Trouble, Failed.Trouble, _page.Runs.Trouble }.Any(t => t?.StopsReading(_time) == true);

    // The runs answered, after a scope was ticked on the token or access was given: My work asks again.
    private void OnPageChanged()
    {
        if (_page.Runs is { IsReading: false, Trouble: null, ReadAt: { } at } && at >= _refusedAt)
        {
            _refusals.Clear();
        }
    }

    private async Task ReadAsync<T>(Load<T> list, string key, JsonTypeInfo<T> type, bool pulled, Func<CancellationToken, Task<T>> read)
        where T : class
    {
        if (!Reads(list, pulled))
        {
            return;
        }

        var isRead = await list.RunAsync(read);
        if (_isStopped)
        {
            return;
        }

        if (IsRefusal(list))
        {
            _refusals[list] = _refusals.GetValueOrDefault(list) + 1;
            _refusedAt = _time.GetUtcNow();
            return;
        }

        _refusals.Remove(list);
        if (isRead && list is { Value: { } value, ReadAt: { } at })
        {
            await _store.SetAsync(_connection.CacheKey, KeyOf(key), value, at, type);
        }
    }

    private bool Reads<T>(Load<T> list, bool pulled)
        where T : class => !_isStopped && _refusals.GetValueOrDefault(list) < RefusalsToLeaveOut && (pulled || list.IsDueOrStored);

    private string KeyOf(string list) => $"phone/{list}/{_connection.ProjectId:N}";
}
