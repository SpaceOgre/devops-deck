using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The query behind my pipeline runs: two list calls (my newest runs by queue time, for the ones not completed; my runs
/// that completed in the chosen days, by finish time), then the state of each failed pull request run's pull request
/// (from a list the app holds, else one read by id; see <see cref="PullRequestLooks"/>), then the timeline of each
/// run shown, at most <see cref="RequestGate.PerRefresh"/> at a time and once per run per refresh. A completed run's
/// timeline does not change, so one already read with the same finish time is kept instead of read again. A failed stage
/// whose approval check did not pass also reads that approval (<see cref="StagesAsync"/>).
/// </summary>
public static class LoadPipelineRuns
{
    /// <summary>How many of my newest runs are read to find the ones not completed.</summary>
    public const int ActiveTop = 50;

    /// <summary>How many of my recently completed runs are read (successes included: they replace older failures).</summary>
    public const int CompletedTop = 100;

    /// <summary>The same for a window longer than <see cref="PipelineRunRules.RecentDays"/> days.</summary>
    public const int LongCompletedTop = 500;

    /// <summary>The most pull requests whose state is followed, newest failures first.</summary>
    public const int MaxPullRequests = 50;

    /// <summary>
    /// The most pull requests read in one refresh; the rest are read by the next ones, and count as open until then.
    /// </summary>
    public const int MaxPullRequestReads = 10;

    /// <summary>How long an abandoned pull request is taken as abandoned before it is read again (it can be reactivated).</summary>
    public static readonly TimeSpan AbandonedFor = TimeSpan.FromDays(1);

    /// <summary>How long an open pull request is taken as open before it is read again.</summary>
    public static readonly TimeSpan OpenFor = TimeSpan.FromMinutes(5);
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"build/runs/mine/{connection.ProjectId:N}";
    }

    /// <param name="connection">The active connection.</param>
    /// <param name="previous">The last list read (or cached), whose completed runs' timelines are kept; null for none.</param>
    /// <param name="time">The clock (for the last days).</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    public static Task<PipelineRunList> RunAsync(
        ActiveConnection connection,
        PipelineRunList? previous,
        TimeProvider time,
        CancellationToken cancellationToken) =>
        RunAsync(connection, previous, null, time, cancellationToken);

    /// <summary>The same, with what the caller holds already.</summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="previous">The last list read (or cached); null for none.</param>
    /// <param name="notificationRuns">The runs read while the window was hidden; null for none.</param>
    /// <param name="time">The clock (for the last days).</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <param name="days">How many days back failed runs are read.</param>
    /// <param name="isHidden">Whether the user hid a run; null: none is hidden.</param>
    /// <param name="held">
    /// A pull request as a list the caller holds has it, and when that list was read: it is not read again. Null: every
    /// failed run's pull request is read by id.
    /// </param>
    internal static async Task<PipelineRunList> RunAsync(
        ActiveConnection connection,
        PipelineRunList? previous,
        PipelineRunList? notificationRuns,
        TimeProvider time,
        CancellationToken cancellationToken,
        int days = PipelineRunRules.RecentDays,
        Func<PipelineRunSnapshot, bool>? isHidden = null,
        Func<int, (PullRequestSnapshot Pull, DateTimeOffset ReadAt)?>? held = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        var me = await connection.GetUserIdAsync(cancellationToken);
        var now = time.GetUtcNow();
        var activeCall = connection.Builds.ListRunsAsync(
            connection.Project, me, BuildQueryOrder.QueueTimeDescending, ActiveTop, cancellationToken: cancellationToken);
        var completedCall = CompletedAsync(connection, me, now, days, cancellationToken);
        await Task.WhenAll(activeCall, completedCall);
        var active = (await activeCall).Where(b => b.Status != BuildStatus.Completed).Select(Map).ToList();
        var (completed, olderNotRead) = await completedCall;
        using var gate = new RequestGate(RequestGate.PerRefresh);
        var deploy = DeployPipelines.Of(connection.Profile.Deployments);
        var looks = new PullRequestLooks(connection, [previous, notificationRuns], now, gate, held);
        var (read, _) = await SelectWithStagesAsync(
            connection,
            async rejected =>
            {
                await looks.ReadAsync(PipelineRunRules.Failures(active, completed, now, days, deploy, rejected), cancellationToken);
                return PipelineRunRules.Select(active, completed, now, days, looks.IsClosed, isHidden, deploy, rejected);
            },
            previous,
            notificationRuns,
            gate,
            cancellationToken);
        return read with { PullRequests = looks.Kept, OlderNotRead = olderNotRead };
    }
    /// <summary>Completed runs only. Keep successes in the query so they still suppress superseded failures.</summary>
    internal static async Task<PipelineRunList> ForNotificationsAsync(
        ActiveConnection connection,
        PipelineRunList? previous,
        PipelineRunList? foreground,
        TimeProvider time,
        CancellationToken cancellationToken,
        Func<PipelineRunSnapshot, bool>? isHidden = null,
        Func<int, (PullRequestSnapshot Pull, DateTimeOffset ReadAt)?>? held = null)
    {
        var me = await connection.GetUserIdAsync(cancellationToken);
        var now = time.GetUtcNow();
        var (completed, _) = await CompletedAsync(connection, me, now, PipelineRunRules.RecentDays, cancellationToken);
        var deploy = DeployPipelines.Of(connection.Profile.Deployments);
        // No request for a pull request's state here: only what the app already knows.
        using var gate = new RequestGate(RequestGate.PerRefresh);
        var looks = new PullRequestLooks(connection, [previous, foreground], now, gate, held);
        var (read, _) = await SelectWithStagesAsync(
            connection,
            rejected => Task.FromResult<IReadOnlyList<PipelineRunSnapshot>>(
            [
                .. PipelineRunRules.Select([], completed, now, isClosed: looks.IsClosed, isHidden: isHidden, deployPipelines: deploy, rejected: rejected)
                    .Where(r => r.Result == RunResult.Failed && isHidden?.Invoke(r) != true),
            ]),
            previous,
            foreground,
            gate,
            cancellationToken);
        // An unread timeline or approval can conceal a rejection. Try again on the next poll before alerting.
        return read with { Runs = [.. read.Runs.Where(r => r.HasCompleteStages)], PullRequests = looks.Kept };
    }

    /// <summary>
    /// My runs that failed and still matter, newest first (the phone app's My work): one list call, my completed runs of
    /// the last <see cref="PipelineRunRules.RecentDays"/> days, so a run that is going does not take a failure away yet. Then
    /// the pull requests <paramref name="held"/> does not have, and the timeline of each run shown that neither
    /// <paramref name="previous"/> nor <paramref name="known"/> has.
    /// </summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="previous">The last list read this way; null for none.</param>
    /// <param name="known">Runs another list read with their stages.</param>
    /// <param name="held">A pull request as a list the caller holds has it, and when that list was read.</param>
    /// <param name="top">The most runs shown, and so the most timelines read.</param>
    /// <param name="time">The clock (for the last days).</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    public static async Task<PipelineRunList> FailedAsync(
        ActiveConnection connection,
        PipelineRunList? previous,
        IReadOnlyList<PipelineRunSnapshot> known,
        Func<int, (PullRequestSnapshot Pull, DateTimeOffset ReadAt)?> held,
        int top,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        var me = await connection.GetUserIdAsync(cancellationToken);
        var now = time.GetUtcNow();
        var (completed, _) = await CompletedAsync(connection, me, now, PipelineRunRules.RecentDays, cancellationToken);
        var deploy = DeployPipelines.Of(connection.Profile.Deployments);
        using var gate = new RequestGate(RequestGate.PerRefresh);
        var looks = new PullRequestLooks(connection, [previous], now, gate, held);
        var (read, _) = await SelectWithStagesAsync(
            connection,
            async rejected =>
            {
                var failures = PipelineRunRules.Failures([], completed, now, deployPipelines: deploy, rejected: rejected).Where(r => r.Result == RunResult.Failed).ToList();
                await looks.ReadAsync(failures, cancellationToken);
                return [.. failures.Where(r => r.PullRequestId is not { } pr || !looks.IsClosed(pr)).Take(top)];
            },
            previous,
            new PipelineRunList(known, PipelineRunList.CurrentStageVersion),
            gate,
            cancellationToken);
        return read with { PullRequests = looks.Kept };
    }

    // Whether a run is rejected is only known from its stages, and a rejected run replaces no failure: so the runs are
    // chosen, their stages read, and chosen again while that shows another rejected one. Each run is read once.
    private static async Task<(PipelineRunList List, IReadOnlySet<int> Rejected)> SelectWithStagesAsync(
        ActiveConnection connection,
        Func<IReadOnlySet<int>, Task<IReadOnlyList<PipelineRunSnapshot>>> select,
        PipelineRunList? previous,
        PipelineRunList? foreground,
        RequestGate gate,
        CancellationToken cancellationToken)
    {
        var rejected = new HashSet<int>(
            (previous?.Runs ?? []).Concat(foreground?.Runs ?? []).Where(r => r.IsRejected).Select(r => r.Id));
        var read = new Dictionary<int, PipelineRunSnapshot>();
        while (true)
        {
            var shown = await select(rejected);
            var unread = await WithStagesAsync(connection, shown.Where(r => !read.ContainsKey(r.Id)), previous, foreground, gate, cancellationToken);
            foreach (var run in unread.Runs)
            {
                read[run.Id] = run;
            }

            var found = false;
            foreach (var run in unread.Runs.Where(r => r.IsRejected))
            {
                found |= rejected.Add(run.Id);
            }

            if (!found)
            {
                return (new PipelineRunList([.. shown.Select(r => read[r.Id])], PipelineRunList.CurrentStageVersion), rejected);
            }
        }
    }

    private static async Task<(List<PipelineRunSnapshot> Runs, bool OlderNotRead)> CompletedAsync(
        ActiveConnection connection, Guid me, DateTimeOffset now, int days, CancellationToken cancellationToken)
    {
        var top = days > PipelineRunRules.RecentDays ? LongCompletedTop : CompletedTop;
        var builds = await connection.Builds.ListRunsAsync(
            connection.Project, me, BuildQueryOrder.FinishTimeDescending, top, BuildStatus.Completed,
            now - TimeSpan.FromDays(days), cancellationToken);
        return (builds.Where(b => b.Status == BuildStatus.Completed).Select(Map).ToList(), builds.Count >= top);
    }
    // What is known about the failed runs' pull requests in one refresh: what a list the app holds says (only one that
    // has refreshed since the app started), else what was read before, else one read by id.
    private sealed class PullRequestLooks
    {
        private readonly ActiveConnection _connection;
        private readonly DateTimeOffset _now;
        private readonly RequestGate _gate;
        private readonly Func<int, (PullRequestSnapshot Pull, DateTimeOffset ReadAt)?>? _held;
        private readonly Dictionary<int, PullRequestLook> _known = [];
        private readonly Dictionary<int, PullRequestLook> _kept = [];
        private int _reads = MaxPullRequestReads;

        public PullRequestLooks(ActiveConnection connection, IEnumerable<PipelineRunList?> earlier, DateTimeOffset now, RequestGate gate, Func<int, (PullRequestSnapshot Pull, DateTimeOffset ReadAt)?>? held)
        {
            _connection = connection;
            _held = held;
            _now = now;
            _gate = gate;
            foreach (var look in earlier.SelectMany(l => l?.PullRequests ?? []).OrderBy(e => e.ReadAt))
            {
                _known[look.Id] = look;
                _kept[look.Id] = look;
            }
        }

        // What the next refresh starts from; an open answer is dropped once it is too old to be used.
        public IReadOnlyList<PullRequestLook>? Kept
        {
            get
            {
                List<PullRequestLook> kept = [.. _kept.Values.Where(l => l.State != PullRequestLookState.Open || _now - l.ReadAt < OpenFor)];
                return kept.Count == 0 ? null : kept;
            }
        }

        public bool IsClosed(int id)
        {
            var known = _kept.GetValueOrDefault(id);
            if (_held?.Invoke(id) is not { } held)
            {
                return known is { State: not PullRequestLookState.Open };
            }

            // Completed cannot change back; an abandoned one read since the list was may have been abandoned after it.
            return PullRequestRules.Closed(held.Pull) is not null
                || known?.State == PullRequestLookState.Completed
                || (known?.State == PullRequestLookState.Abandoned && known.ReadAt > held.ReadAt);
        }

        public async Task ReadAsync(IEnumerable<PipelineRunSnapshot> failures, CancellationToken cancellationToken)
        {
            var reads = new List<int>();
            foreach (var id in failures.Select(r => r.PullRequestId).OfType<int>().Distinct().Take(MaxPullRequests))
            {
                if (_held?.Invoke(id) is { } held)
                {
                    if (held.Pull.State is PullRequestState.Completed or PullRequestState.Abandoned)
                    {
                        var state = held.Pull.State == PullRequestState.Completed ? PullRequestLookState.Completed : PullRequestLookState.Abandoned;
                        _kept[id] = new PullRequestLook(id, state, held.ReadAt);
                    }

                    continue;
                }

                if (_kept.TryGetValue(id, out var look)
                    && (look.State == PullRequestLookState.Completed
                        || _now - look.ReadAt < (look.State == PullRequestLookState.Abandoned ? AbandonedFor : OpenFor)))
                {
                    continue;
                }

                if (_reads > 0)
                {
                    _reads--;
                    reads.Add(id);
                }
            }

            foreach (var look in await Task.WhenAll(reads.Select(id => ReadOneAsync(id, cancellationToken))))
            {
                _kept[look.Id] = look;
            }
        }

        private async Task<PullRequestLook> ReadOneAsync(int id, CancellationToken cancellationToken)
        {
            try
            {
                var read = await _gate.RunAsync(ct => _connection.Git.GetPullRequestAsync(_connection.Project, id, ct), cancellationToken);
                var state = read.Status switch
                {
                    PullRequestStatus.Completed => PullRequestLookState.Completed,
                    PullRequestStatus.Abandoned => PullRequestLookState.Abandoned,
                    _ => PullRequestLookState.Open,
                };
                return new PullRequestLook(id, state, _now);
            }
            catch (AdoApiException)
            {
                // Keep what was known; one never read counts as open, and is not asked for again at once.
                return _known.TryGetValue(id, out var before) && before.State != PullRequestLookState.Open
                    ? before
                    : new PullRequestLook(id, PullRequestLookState.Open, _now);
            }
        }
    }
    private static async Task<PipelineRunList> WithStagesAsync(
        ActiveConnection connection,
        IEnumerable<PipelineRunSnapshot> shown,
        PipelineRunList? previous,
        PipelineRunList? foreground,
        RequestGate gate,
        CancellationToken cancellationToken)
    {
        // Stages cached by an older version of the app hold less (or mean something else): read them again.
        var earlier = (previous is { HasCurrentStages: true } ? previous.Runs : [])
            .Concat(foreground is { HasCurrentStages: true } ? foreground.Runs : []);
        var runs = await RunStages.ReadAsync(connection, shown, earlier, _ => true, gate, cancellationToken);
        return new PipelineRunList(runs, PipelineRunList.CurrentStageVersion);
    }

    /// <summary>
    /// One run's stages from its timeline (<c>GET {project}/_apis/build/builds/{id}/timeline</c>), and for each failed
    /// stage with an approval check that did not pass, that approval
    /// (<c>GET {project}/_apis/pipelines/approvals/{id}?$expand=steps</c>), to tell a rejection from a failure. An
    /// approval that cannot be read is marked <see cref="StageSnapshot.ApprovalUnread"/>, so it is read
    /// again on the next refresh).
    /// </summary>
    public static async Task<IReadOnlyList<StageSnapshot>> StagesAsync(ActiveConnection connection, int buildId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var timeline = await connection.Builds.GetTimelineAsync(connection.Project, buildId, cancellationToken);
        var approvals = new Dictionary<Guid, Approval>();
        var errors = new Dictionary<Guid, string>();
        foreach (var id in PipelineRunRules.ApprovalChecksToRead(timeline.Records))
        {
            try
            {
                approvals[id] = await connection.Approvals.GetAsync(connection.Project, id, cancellationToken);
            }
            catch (AdoApiException e)
            {
                // The stage shows as failed, with this (safe) message under it.
                errors[id] = e.Message;
            }
        }

        return PipelineRunRules.Stages(timeline.Records, approvals, errors);
    }

    /// <summary>Maps one run, without its stages.</summary>
    public static PipelineRunSnapshot Map(Build build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var trigger = build.TriggerInfo;
        var pullRequest = Text(trigger, "pr.number") is { } number
            && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                ? id
                : PipelineRunRules.PullRequestId(build.SourceBranch);
        var message = Text(trigger, "ci.message")?.Split('\n')[0].Trim();
        return new PipelineRunSnapshot(
            build.Id,
            build.Definition?.Id ?? 0,
            build.Definition?.Name ?? "Pipeline",
            build.BuildNumber ?? build.Id.ToString(CultureInfo.InvariantCulture),
            PipelineRunRules.Map(build.Status),
            build.Status == BuildStatus.Completed ? PipelineRunRules.Map(build.Result) : RunResult.None,
            build.SourceBranch ?? string.Empty,
            pullRequest,
            string.IsNullOrWhiteSpace(build.SourceVersion) ? null : build.SourceVersion,
            string.IsNullOrEmpty(message) ? null : message,
            build.RequestedFor?.DisplayName ?? build.RequestedFor?.UniqueName ?? "someone",
            PipelineRunRules.ReasonText(build.Reason),
            build.QueueTime,
            build.StartTime,
            build.FinishTime,
            build.Links?.Web?.Href,
            null,
            build.RequestedFor?.Id,
            build.RequestedFor?.Descriptor)
        {
            Repository = build.Repository,
            ParametersKey = ParametersKey(build),
        };
    }

    // The template parameters as one hash, so two runs can be told to do the same without keeping the values; null when
    // the list carries none.
    private static string? ParametersKey(Build build)
    {
        var parameters = (build.TemplateParameters?.Keys ?? [])
            .Order(StringComparer.Ordinal)
            .Select(name => (Name: name, Value: string.IsNullOrWhiteSpace(name) ? null : build.GetTemplateParameter(name)))
            .Where(p => p.Value is not null)
            .ToList();
        return parameters.Count == 0
            ? null
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', parameters.Select(p => $"{p.Name}\0{p.Value}")))));
    }

    // The trigger info's values are strings in practice; anything else is ignored.
    private static string? Text(IReadOnlyDictionary<string, JsonElement>? values, string key) =>
        values is not null && values.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
