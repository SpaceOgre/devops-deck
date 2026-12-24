using System.Globalization;
using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What a refresh reads again of a pull request beside its row in the list.</summary>
[Flags]
internal enum PullRequestReadParts
{
    None = 0,
    Statuses = 1,
    Evaluations = 2,
    Threads = 4,
    All = Statuses | Evaluations | Threads,
}

/// <summary>
/// The threads, statuses and policy evaluations last read of each of my own pull requests, so that a refresh reads them
/// again only when something can have changed: the list's row differs, <see cref="MaxAge"/> has passed, a pane shows it, or
/// it was outdated (F5, a write, a run seen to start or finish). What is still moving is read every time: a running check's
/// statuses and evaluations, and the statuses of one in the merge queue. One instance per connection, in memory only.
/// The list's row says votes, a push, draft, auto-complete, conflicts and tags; it does not say comments and checks.
/// </summary>
public sealed class PullRequestDetailReads
{
    /// <summary>
    /// How old a kept read may be when a refresh uses it: five minutes less one refresh of a shown list (45 s), so what a
    /// row shows is never older than five while its page is shown. A page that is left polls every five minutes, so what it
    /// last kept can get about nine minutes old before that poll, which then reads everything. It is under
    /// <see cref="SyncSchedule.HiddenInterval"/>, so nothing kept before a hidden window's read is used after it: the row has
    /// what a notification spoke of once the window is shown again.
    /// </summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(45);

    /// <summary>
    /// How long after a write to a pull request what is read of it is not used again: Azure DevOps may answer at first with
    /// the policies and statuses from before it.
    /// </summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(1);

    private static readonly ConditionalWeakTable<ActiveConnection, PullRequestDetailReads> _shared = [];

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<int, Kept> _kept = [];
    private readonly Dictionary<object, int> _shown = [];
    private readonly Dictionary<int, long> _outdated = [];
    private readonly Dictionary<int, DateTimeOffset> _settled = [];
    private long _allOutdated;
    private long _mark;

    private PullRequestDetailReads(TimeProvider time) => _time = time;

    /// <summary>The instance of <paramref name="connection"/>, created on first use.</summary>
    public static PullRequestDetailReads For(ActiveConnection connection, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        return _shared.GetValue(connection, _ => new PullRequestDetailReads(time));
    }

    /// <summary>
    /// <paramref name="pane"/> shows the pull request <paramref name="id"/> now (null: none any more): while a pane does, every
    /// refresh reads all of it.
    /// </summary>
    public void Shows(object pane, int? id)
    {
        ArgumentNullException.ThrowIfNull(pane);
        lock (_lock)
        {
            if (id is { } shown)
            {
                _shown[pane] = shown;
            }
            else
            {
                _shown.Remove(pane);
            }
        }
    }

    /// <summary>The next refresh reads all of the pull request <paramref name="id"/>; a read already on its way is not kept.</summary>
    public void Outdate(int id)
    {
        lock (_lock)
        {
            _kept.Remove(id);
            _outdated[id] = ++_mark;
        }
    }

    /// <summary>
    /// The pull request <paramref name="id"/> was written to: every refresh reads all of it until one has that started at
    /// least <see cref="SettleTime"/> after now.
    /// </summary>
    public void Written(int id)
    {
        lock (_lock)
        {
            Outdate(id);
            _settled[id] = _time.GetUtcNow() + SettleTime;
        }
    }

    /// <summary>The next refresh reads everything (F5); a read already on its way is not kept.</summary>
    public void OutdateAll()
    {
        lock (_lock)
        {
            _kept.Clear();
            _outdated.Clear();
            _allOutdated = ++_mark;
        }
    }

    /// <summary>What was read of <paramref name="pr"/> and may still be used, or null: then all of it is read.</summary>
    internal Kept? Find(GitPullRequest pr)
    {
        lock (_lock)
        {
            return _kept.TryGetValue(pr.PullRequestId, out var kept)
                && kept.Row == RowOf(pr)
                && _time.GetUtcNow() - kept.ReadAt < MaxAge
                && !(_settled.TryGetValue(pr.PullRequestId, out var settled) && kept.ReadAt < settled)
                && !_shown.ContainsValue(pr.PullRequestId)
                ? kept
                : null;
        }
    }

    /// <summary>Taken before a read: <see cref="Keep"/> drops one that something outdated meanwhile.</summary>
    internal (long Mark, DateTimeOffset At) Start()
    {
        lock (_lock)
        {
            return (_mark, _time.GetUtcNow());
        }
    }

    /// <summary>
    /// Keeps <paramref name="reads"/> of <paramref name="pr"/>, whose oldest part was read at <paramref name="readAt"/>;
    /// <paramref name="shown"/> is the row they give, which says what is still moving.
    /// </summary>
    internal void Keep(GitPullRequest pr, LoadPullRequests.Reads reads, PullRequestSnapshot shown, bool hasQueue, long mark, DateTimeOffset readAt)
    {
        lock (_lock)
        {
            if (_allOutdated <= mark && _outdated.GetValueOrDefault(pr.PullRequestId) <= mark)
            {
                _kept[pr.PullRequestId] = new Kept(RowOf(pr), reads, Moving(shown, hasQueue), readAt);
            }
        }
    }

    /// <summary>Lets go of the pull requests that are not in the list any more.</summary>
    internal void Retain(IReadOnlySet<int> ids)
    {
        lock (_lock)
        {
            foreach (var gone in _kept.Keys.Where(id => !ids.Contains(id)).ToList())
            {
                _kept.Remove(gone);
            }
        }
    }

    /// <summary>
    /// What can change by itself soon: a check that runs, whose run is queued or whose status another system posts, ends; the merge queue posts
    /// on one that has auto-complete set. A check that waits for someone (a build started by hand, a comment) is not that.
    /// </summary>
    internal static PullRequestReadParts Moving(PullRequestSnapshot pr, bool hasQueue)
    {
        if (pr.Checks.Concat(pr.AutoCompleteOnlyChecks).Any(c => c.State == CheckState.Running || c is { State: CheckState.Waiting } and ({ RunId: not null } or { IsStatus: true })))
        {
            return PullRequestReadParts.Statuses | PullRequestReadParts.Evaluations;
        }

        return hasQueue && MergeQueueState.IsQueuedByAutoComplete(pr) ? PullRequestReadParts.Statuses : PullRequestReadParts.None;
    }

    // All the list says that can change, as one text: a row that differs has been pushed to, voted on, edited or merged into.
    private static string RowOf(GitPullRequest pr) => string.Join(
        '\n',
        new object?[]
        {
            pr.Title, pr.Description, pr.Status, pr.IsDraft, pr.SourceRefName, pr.TargetRefName, pr.MergeStatus,
            pr.LastMergeCommit?.CommitId, pr.LastMergeSourceCommit?.CommitId, pr.AutoCompleteSetBy?.Id, pr.CompletionOptions,
            string.Join(',', pr.CompletionOptions?.AutoCompleteIgnoreConfigIds ?? []),
        }
        .Select(part => Convert.ToString(part, CultureInfo.InvariantCulture))
        .Concat((pr.Reviewers ?? []).Select(r => $"{r.Id} {r.Vote} {r.IsRequired} {r.HasDeclined} {r.IsFlagged}").Order(StringComparer.Ordinal))
        .Concat((pr.Labels ?? []).Select(l => $"{l.Id} {l.Name} {l.Active}").Order(StringComparer.Ordinal)));

    /// <param name="Row">What the list said when it was read.</param>
    /// <param name="Reads">What was read.</param>
    /// <param name="Moving">What a refresh reads again all the same.</param>
    /// <param name="ReadAt">When the oldest part was read.</param>
    internal sealed record Kept(string Row, LoadPullRequests.Reads Reads, PullRequestReadParts Moving, DateTimeOffset ReadAt);
}
