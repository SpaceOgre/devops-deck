using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The query behind the deploy targets: one runs list per run tag (the pipelines of every target with that
/// tag, as many runs as the most any of them asks for) and one per pipeline of the untagged targets, all in one pool (a
/// tag only finds runs: <see cref="DeploymentRules.Counts"/>); then the project's pending approvals (the request the
/// Pipelines slice's approval list sends, <see cref="ApprovalRules.ListTop"/>, shared with it in one <see cref="ApprovalRound"/>) and, in one runs-by-id call, what no list
/// found of: each run of a target pipeline one of them waits in (a hotfix run waiting at production carries only its mode's
/// tag until approved), the run each target ran at the last read (<see cref="DeploymentList.Running"/>) and the runs that
/// were on their way to one; then the timeline of each run that counts for a target, at most <see cref="RequestGate.PerRefresh"/> at a time, except a completed run whose
/// stages the previous list holds with the same last change and finish time (and of <see cref="DeploymentList.CurrentVersion"/>);
/// then, for a failed deploy stage stopped by an approval check, that approval (rejected or timed out?);
/// then, only where what a target runs is not known because a stage was run again, that run's timeline with an earlier attempt, once each (<see cref="RerunRules"/>);
/// then one runs-by-id call for the runs a redeploy deployed again that no list found and no earlier refresh read. A
/// connection without deploy targets reads nothing.
/// Beside those lists, one runs list reads the targets' pipelines' unfinished runs without a tag (a run is tagged by its
/// own first stage, and an old run whose stage was started again is not among the latest), and each run sent from here that no list holds is read by id (<see cref="StartedRuns"/>).
/// </summary>
public static class LoadDeployments
{
    /// <summary>How many unfinished runs of the targets' pipelines one read asks for.</summary>
    public const int UnfinishedTop = 50;

    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source("deployments");
    }

    /// <summary>One runs list a refresh sends: the pipelines, the run tag (null: untagged) and how many runs.</summary>
    /// <param name="Pipelines">The pipeline ids, ascending.</param>
    /// <param name="Tag">The run tag, or null for the latest runs.</param>
    /// <param name="Top">How many runs.</param>
    public sealed record RunsQuery(IReadOnlyList<int> Pipelines, string? Tag, int Top);

    /// <summary>
    /// The runs lists for <paramref name="targets"/>: one per run tag (ignoring case; the union of those targets'
    /// pipelines, the largest <see cref="DeploymentRules.RunsOf"/>) and one per pipeline of the untagged targets (the
    /// largest of theirs), in profile order.
    /// </summary>
    public static IReadOnlyList<RunsQuery> Queries(IReadOnlyList<DeployTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var tagged = targets
            .Where(t => !string.IsNullOrWhiteSpace(t.RunTag))
            .GroupBy(t => t.RunTag!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new RunsQuery(
                [.. g.SelectMany(t => t.Pipelines).Where(p => p > 0).Distinct().Order()],
                g.First().RunTag,
                g.Max(DeploymentRules.RunsOf)));
        var untagged = targets
            .Where(t => string.IsNullOrWhiteSpace(t.RunTag))
            .SelectMany(t => t.Pipelines.Where(p => p > 0).Select(p => (Pipeline: p, Runs: DeploymentRules.RunsOf(t))))
            .GroupBy(x => x.Pipeline)
            .Select(g => new RunsQuery([g.Key], null, g.Max(x => x.Runs)));
        return [.. tagged.Concat(untagged).Where(q => q.Pipelines.Count > 0)];
    }

    /// <inheritdoc cref="RunAsync(ActiveConnection, DeploymentList?, StartedRuns?, CancellationToken, Func{ApprovalRound}?, bool)"/>
    public static Task<DeploymentList> RunAsync(ActiveConnection connection, DeploymentList? previous, CancellationToken cancellationToken) =>
        RunAsync(connection, previous, null, cancellationToken);

    /// <param name="connection">The active connection; its profile names the targets.</param>
    /// <param name="previous">The last list read (or cached), whose completed runs' stages and sources are kept; null for none.</param>
    /// <param name="started">The runs the app sent: those no list holds are read by id; one that is gone (404) is dropped.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <param name="join">The round whose pending approvals, waiting runs and their timelines the approvals' list reads too, asked for once they are needed; null reads all of it here.</param>
    /// <param name="approvalsRefused">Whether the pending approvals are known to be refused: they are not asked for then, as if that failed.</param>
    public static async Task<DeploymentList> RunAsync(
        ActiveConnection connection,
        DeploymentList? previous,
        StartedRuns? started,
        CancellationToken cancellationToken,
        Func<ApprovalRound>? join = null,
        bool approvalsRefused = false)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var profile = connection.Profile;
        if (!profile.HasDeployments)
        {
            return DeploymentList.Empty;
        }

        var queries = Queries(profile.Targets);
        var lists = await Task.WhenAll(queries.Select(q =>
                ListAsync(connection, q, cancellationToken))
            .Append(UnfinishedRunsAsync(connection, cancellationToken)));
        var listed = lists.SelectMany(l => l ?? []).DistinctBy(b => b.Id).ToList();
        if (lists[^1] is null)
        {
            listed.AddRange(await EarlierUnfinishedAsync(connection, previous, listed.Select(b => b.Id).ToHashSet(), cancellationToken));
        }

        var reached = lists[..^1].SelectMany(l => l ?? []).Select(b => b.Id).ToHashSet();
        var round = join?.Invoke() ?? new ApprovalRound(connection, TimeProvider.System);
        var followed = started?.Sent.Select(s => s.Run.Id).ToHashSet() ?? [];
        var (waiting, kept, running, isAll) = await RunsNoListFoundAsync(
            connection, round, previous, [.. listed.Select(b => b.Id)], followed, approvalsRefused, cancellationToken);
        var sent = await StartedRunsAsync(connection, started, listed.Concat(waiting).Select(b => b.Id).ToHashSet(), cancellationToken);
        var found = listed
            .Concat(waiting)
            .Concat(sent)
            .DistinctBy(b => b.Id)
            .Select(Map)
            .Concat(kept)
            .DistinctBy(run => run.Id)
            .Select(run => run with { IsOutsideTheLists = !reached.Contains(run.Id) })
            .Where(run => followed.Contains(run.Id) || profile.Targets.Any(t => DeploymentRules.Counts(t, run, profile.Deployments)))
            .OrderByDescending(r => r.QueuedAt)
            .ThenByDescending(r => r.Id)
            .ToList();

        var current = previous is { IsCurrent: true } ? previous : null;
        var read = (current?.Runs ?? [])
            .Where(r => (r.Stages ?? r.StagesBefore) is not null)
            .ToDictionary(r => r.Id);
        IReadOnlyCollection<string> stages = [.. profile.Targets.Select(t => t.Stage).Distinct(StringComparer.OrdinalIgnoreCase)];
        using var gate = new RequestGate(RequestGate.PerRefresh);
        var runs = await Task.WhenAll(found.Select(async run =>
        {
            if (run.IsDeleted)
            {
                return run;
            }

            var before = read.GetValueOrDefault(run.Id);
            var known = before?.Stages ?? before?.StagesBefore;
            var isAsItWas = run.IsCompleted && before is { IsCompleted: true, Stages: not null }
                && before.LastChangedAt == run.LastChangedAt && before.FinishedAt == run.FinishedAt;
            if (isAsItWas && !before!.Stages!.Any(s => s.CheckUnread))
            {
                return run with { Stages = before!.Stages };
            }

            try
            {
                var timeline = await gate.RunAsync(ct => round.TimelineAsync(run.Id, run.IsCompleted, ct), cancellationToken);
                var approvals = await StoppingApprovalsAsync(connection, gate, timeline.Records, stages, cancellationToken);
                return run with
                {
                    TimelineError = null,
                    StagesBefore = null,
                    Stages =
                    [
                        .. DeploymentRules.Stages(timeline.Records, run.IsCompleted, approvals)
                            .Select(s => RerunRules.Remember(s, known?.FirstOrDefault(b => string.Equals(b.Identifier, s.Identifier, StringComparison.OrdinalIgnoreCase)))),
                    ],
                };
            }
            catch (AdoApiException) when (isAsItWas)
            {
                // Only what stopped it was still to be read.
                return run with { Stages = before!.Stages };
            }
            catch (AdoApiException e)
            {
                // Whether this run deployed its targets is unknown until a later refresh reads its timeline. What it was known
                // to have done is kept: without it an older version would be said to run where it does.
                return run with { TimelineError = e.Message, StagesBefore = run.Stages is null ? known : null };
            }
        }));

        var (sources, areAllSources) = await SourcesAsync(connection, runs, current?.Sources ?? [], cancellationToken);
        var list = new DeploymentList(runs, sources, DeploymentList.CurrentVersion);
        list = await WithEarlierAttemptsAsync(connection, gate, list, cancellationToken);
        List<(RunsQuery Query, IReadOnlyList<Build> Runs)> answered = [.. queries.Select((q, i) => (q, lists[i] ?? []))];
        running = RunningOf(list, running, profile);
        return list with
        {
            Running = running,
            ReadUntil = new[] { ReadUntilOf(previous) }.Concat(listed.Select(b => b.QueueTime)).Max(),
            Missed = MissedOf(list, running, previous, answered, profile),
            ReachedSince = ReachedOf(answered, profile),
            IsPartial = lists[^1] is null || !isAll || !areAllSources,
        };
    }

    // What a target runs is not known since a stage of a run was run again (RerunRules): how its earlier attempts ended is read,
    // the newest first, one timeline a run and refresh, and kept for good. One Azure DevOps no longer has is not asked for again;
    // any other failure tries again with a next refresh, after what else the run needs.
    private static async Task<DeploymentList> WithEarlierAttemptsAsync(
        ActiveConnection connection, RequestGate gate, DeploymentList list, CancellationToken cancellationToken)
    {
        var deleted = list.Runs.Where(r => r.IsDeleted).Select(r => r.Id).ToHashSet();
        var wanted = Unsettled(list, connection.Profile)
            .Where(u => !deleted.Contains(u.RunId))
            .Select(u => (u.RunId, Stage: list.Runs.First(r => r.Id == u.RunId).Stages?
                .FirstOrDefault(s => string.Equals(s.Identifier, u.Stage, StringComparison.OrdinalIgnoreCase))))
            .Select(u => (u.RunId, Next: u.Stage is null ? null : RerunRules.NextToRead(u.Stage)))
            .Where(u => u.Next is not null)
            .OrderBy(u => u.Next!.Tries)
            .DistinctBy(u => u.RunId)
            .ToDictionary(u => u.RunId, u => u.Next!.TimelineId);
        if (wanted.Count == 0)
        {
            return list;
        }

        var runs = await Task.WhenAll(list.Runs.Select(async run =>
        {
            if (!wanted.TryGetValue(run.Id, out var timelineId))
            {
                return run;
            }

            try
            {
                var timeline = await gate.RunAsync(ct => connection.Builds.GetEarlierTimelineAsync(connection.Project, run.Id, timelineId, ct), cancellationToken);
                return RerunRules.WithTimeline(run, timelineId, timeline.Records);
            }
            catch (AdoApiException e) when (e.Kind == AdoErrorKind.NotFound)
            {
                return RerunRules.WithTimeline(run, timelineId, null);
            }
            catch (AdoApiException)
            {
                return RerunRules.WithoutAnswer(run, timelineId);
            }
        }));
        return list with { Runs = runs };
    }

    // The runs whose stage was run again, or that could not be read since, for which what a target runs is not known, each with that stage.
    private static IEnumerable<(int RunId, string Stage)> Unsettled(DeploymentList list, ConnectionProfile profile) =>
        DeploymentRules.StateOfAll(list, profile)
            .SelectMany(t => (t.Now switch
            {
                NotKnownSinceRerun since => since.Reruns,
                NotKnownRunUnread unread => [unread.Unread],
                NotKnownRunsMissed or NoSuccessRead or RunsThere => [],
            }).Select(d => (d.RunId, t.Target.Stage)));

    // A cache written before the time was kept: by its newest run.
    private static DateTimeOffset? ReadUntilOf(DeploymentList? list) => list?.ReadUntil ?? list?.Runs.Max(r => r.QueuedAt);

    /// <summary>
    /// The targets whose run in <paramref name="running"/> may not be what they run any more, by key: no list of the target
    /// holds it (another environment's may), and one of them came back full with only runs queued after the newest one read before, so what ran between them
    /// is not known. A run queued after that list's oldest one (its tag is not there yet) is not behind such a gap. It stays
    /// so while the target runs that same run: a success in a list ends it.
    /// </summary>
    private static List<string> MissedOf(
        DeploymentList list,
        IReadOnlyDictionary<string, int> running,
        DeploymentList? previous,
        IReadOnlyList<(RunsQuery Query, IReadOnlyList<Build> Runs)> read,
        ConnectionProfile profile)
    {
        var until = ReadUntilOf(previous);
        return
        [
            .. from target in profile.Targets
               where running.ContainsKey(target.Key)
               let id = running[target.Key]
               let run = list.Runs.FirstOrDefault(r => r.Id == id)
               let own = read.Where(r => IsOf(r.Query, target)).ToList()
               where !own.Any(r => r.Runs.Any(b => b.Id == id))
                   && ((previous?.Missed?.Contains(target.Key) == true && previous.Running?.GetValueOrDefault(target.Key) == id)
                       || own.Any(r => r.Runs.Count >= r.Query.Top
                           && r.Runs.Min(b => b.QueueTime) is { } oldest && !(run?.QueuedAt >= oldest)
                           && (until is null ? previous?.Running is not null : oldest > until)))
               select target.Key,
        ];
    }

    private static bool IsOf(RunsQuery query, DeployTarget target) => string.IsNullOrWhiteSpace(target.RunTag)
        ? query.Tag is null && query.Pipelines.Any(target.Pipelines.Contains)
        : string.Equals(query.Tag, target.RunTag, StringComparison.OrdinalIgnoreCase);

    // A full list reaches back to its oldest run; one that is not full holds everything.
    private static Dictionary<string, DateTimeOffset> ReachedOf(
        IReadOnlyList<(RunsQuery Query, IReadOnlyList<Build> Runs)> read, ConnectionProfile profile)
    {
        var reached = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in profile.Targets)
        {
            var own = read.Where(r => IsOf(r.Query, target)).ToList();
            if (own.Count > 1 && own.Where(r => r.Runs.Count >= r.Query.Top).Max(r => r.Runs.Min(b => b.QueueTime)) is { } since)
            {
                reached[target.Key] = since;
            }
        }

        return reached;
    }

    /// <summary>
    /// The run each target runs now, by its key: the newest success of <paramref name="list"/>, except while the run it ran
    /// before (<paramref name="before"/>) could not be read, or no success is in the list: then still that one.
    /// </summary>
    public static IReadOnlyDictionary<string, int> RunningOf(DeploymentList list, IReadOnlyDictionary<string, int> before, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(profile);
        var running = new Dictionary<string, int>();
        foreach (var target in profile.Targets)
        {
            var known = before.TryGetValue(target.Key, out var id) ? id : (int?)null;
            var isUnread = known is not null && list.Runs.FirstOrDefault(r => r.Id == known)?.Stages is null;
            if ((isUnread ? known : DeploymentRules.StateOf(target, list, profile).Current?.RunId ?? known) is { } now)
            {
                running[target.Key] = now;
            }
        }

        return running;
    }

    /// <summary>
    /// The runs of the targets' pipelines that pending approvals wait in, among <paramref name="approvals"/>, that are not
    /// among <paramref name="found"/>: their ids, ascending, once each.
    /// </summary>
    public static IReadOnlyList<int> WaitingRunIds(IEnumerable<Approval> approvals, IReadOnlyList<DeployTarget> targets, IReadOnlyCollection<int> found)
    {
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(found);
        var pipelines = targets.SelectMany(t => t.Pipelines).ToHashSet();
        return
        [
            .. approvals
                .Where(a => a.Status == ApprovalStatus.Pending && a.Pipeline is { Id: { } pipeline } && pipelines.Contains(pipeline))
                .Select(a => a.Pipeline!.Owner?.Id)
                .OfType<int>()
                .Where(id => id > 0 && !found.Contains(id))
                .Distinct()
                .Order(),
        ];
    }

    private static async Task<IReadOnlyList<Build>?> ListAsync(ActiveConnection connection, RunsQuery query, CancellationToken cancellationToken) =>
        await connection.Builds.ListDefinitionRunsAsync(connection.Project, [.. query.Pipelines], query.Tag, query.Top, cancellationToken: cancellationToken);

    // A tag only finds a run once the run has it, and the pipeline adds it from its first stage: the unfinished runs of
    // the targets' pipelines, without a tag, find it from the start. For an untagged target they find an old run whose stage
    // was started again (a rollback), which is not among its latest. A refusal (null)
    // leaves the other lists, and the runs it found before (EarlierUnfinishedAsync).
    private static async Task<IReadOnlyList<Build>?> UnfinishedRunsAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        var pipelines = connection.Profile.Targets
            .SelectMany(t => t.Pipelines)
            .Where(p => p > 0)
            .Distinct()
            .ToList();
        if (pipelines.Count == 0)
        {
            return [];
        }

        try
        {
            return await connection.Builds.ListUnfinishedRunsAsync(connection.Project, pipelines, UnfinishedTop, cancellationToken);
        }
        catch (AdoApiException)
        {
            return null;
        }
    }

    // The unfinished runs without a run tag of the last read, read by id in one call (so a finished one is seen as such).
    // A failure leaves them out until the next refresh.
    private static async Task<IReadOnlyList<Build>> EarlierUnfinishedAsync(
        ActiveConnection connection,
        DeploymentList? previous,
        HashSet<int> found,
        CancellationToken cancellationToken)
    {
        var tags = connection.Profile.Targets.Select(t => t.RunTag).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = (previous is { IsCurrent: true } ? previous.Runs : [])
            .Where(r => !r.IsCompleted && !r.Tags.Any(tags.Contains) && !found.Contains(r.Id))
            .Select(r => r.Id)
            .Order()
            .ToList();
        if (missing.Count == 0)
        {
            return [];
        }

        try
        {
            return await connection.Builds.ListRunsByIdAsync(connection.Project, missing, cancellationToken);
        }
        catch (AdoApiException)
        {
            return [];
        }
    }

    // The runs the app sent that no list found, one request each: 404 says there is none, so it is followed no longer;
    // any other failure tries again with the next refresh.
    private static async Task<IReadOnlyList<Build>> StartedRunsAsync(
        ActiveConnection connection,
        StartedRuns? started,
        HashSet<int> found,
        CancellationToken cancellationToken)
    {
        var runs = new List<Build>();
        foreach (var id in (started?.Sent ?? []).Select(s => s.Run.Id).Where(id => !found.Contains(id)))
        {
            try
            {
                runs.Add(await connection.Builds.GetRunAsync(connection.Project, id, cancellationToken));
            }
            catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound)
            {
                started!.Remove(id);
            }
            catch (AdoApiException)
            {
                // Still shown from what the send said.
            }
        }

        return runs;
    }

    // The runs no list found that still count: those pending approvals wait in (one list of the project's pending approvals),
    // the run each target ran at the last read, those that leave that not known, and the runs that were on their way to one, all in one runs-by-id call. When
    // that fails, a run a target runs stays as it was read before and the others are left out until the next refresh. One
    // Azure DevOps no longer has (its retention deleted it) stays as it was read too: it is what runs there. It is not
    // asked for again.
    private static async Task<(IReadOnlyList<Build> Read, IReadOnlyList<DeployRunSnapshot> Kept, IReadOnlyDictionary<string, int> Running, bool IsAll)> RunsNoListFoundAsync(
        ActiveConnection connection,
        ApprovalRound round,
        DeploymentList? previous,
        IReadOnlyCollection<int> found,
        HashSet<int> following,
        bool approvalsRefused,
        CancellationToken cancellationToken)
    {
        var profile = connection.Profile;
        var known = previous is { IsCurrent: true } ? previous : null;

        // Version 2 meant the same by a stage that succeeded: enough for a run a target runs that can be read no more.
        IReadOnlyList<DeployRunSnapshot> before = previous is { Version: 2 or DeploymentList.CurrentVersion } ? previous.Runs : [];
        var deleted = before.Where(r => r.IsDeleted).Select(r => r.Id).ToHashSet();
        var running = previous?.Running ?? (known is null ? new Dictionary<string, int>() : RunningOf(known, new Dictionary<string, int>(), profile));
        var missing = running.Where(r => profile.Target(r.Key) is not null).Select(r => r.Value).Where(id => !found.Contains(id)).Distinct().ToList();
        var onTheirWay = (known?.Runs ?? [])
            .Where(r => !found.Contains(r.Id) && !following.Contains(r.Id) && DeploymentOverlay.IsOnItsWay(r, profile))
            .Select(r => r.Id);

        // While what a target runs is not known for a run that was run again or could not be read, that run is why: without it an older one would be said to.
        var rerun = (known is null ? [] : Unsettled(known, profile)).Select(u => u.RunId).Where(id => !found.Contains(id)).Distinct().ToList();
        var waiting = approvalsRefused ? new WaitingRunsNotRead() : await WaitingIdsAsync(connection, round, found, cancellationToken);
        List<int> ids = [.. (waiting is WaitingRunsRead { Ids: var held } ? held : []).Concat(missing.Concat(rerun).Concat(onTheirWay).Where(id => !deleted.Contains(id))).Distinct().Order()];
        IReadOnlyList<Build>? read = null;
        try
        {
            read = ids.Count == 0 ? [] : await round.RunsAsync(ids, cancellationToken);
        }
        catch (AdoApiException)
        {
            // Tried again with the next refresh.
        }

        var kept = missing.Union(rerun)
            .Where(id => read?.Any(b => b.Id == id) != true)
            .Select(id => before.FirstOrDefault(r => r.Id == id))
            .OfType<DeployRunSnapshot>()
            .Select(run => read is null ? run : run with { IsDeleted = true })
            .ToList();
        if (read is not null)
        {
            // Gone with nothing known of it, or no longer one that deploys the target (the profile changed): not asked for again.
            var runs = read.Select(Map).Concat(kept).DistinctBy(r => r.Id).ToDictionary(r => r.Id);
            running = running
                .Where(r => !missing.Contains(r.Value)
                    || (profile.Target(r.Key) is { } target && runs.TryGetValue(r.Value, out var run) && DeploymentRules.Counts(target, run, profile.Deployments)))
                .ToDictionary(r => r.Key, r => r.Value);
        }

        return (read ?? [], kept, running, waiting is WaitingRunsRead && read is not null);
    }

    // The runs pending approvals wait in that no runs list found. The approvals may be refused where the runs are not.
    private static async Task<WaitingRuns> WaitingIdsAsync(ActiveConnection connection, ApprovalRound round, IReadOnlyCollection<int> found, CancellationToken cancellationToken)
    {
        try
        {
            var pending = await round.PendingAsync(cancellationToken);
            return new WaitingRunsRead(WaitingRunIds(pending, connection.Profile.Targets, found));
        }
        catch (AdoApiException)
        {
            return new WaitingRunsNotRead();
        }
    }

    // The approvals of a failed deploy stage's checks that did not pass (DeploymentRules.ApprovalChecksToRead), each one
    // request: what tells a rejection from a timeout. One that cannot be read is left out; its stage is marked CheckUnread
    // and read again on the next refresh.
    private static async Task<IReadOnlyDictionary<Guid, Approval>> StoppingApprovalsAsync(
        ActiveConnection connection,
        RequestGate gate,
        IReadOnlyList<TimelineRecord>? records,
        IReadOnlyCollection<string> stages,
        CancellationToken cancellationToken)
    {
        var approvals = new Dictionary<Guid, Approval>();
        foreach (var id in DeploymentRules.ApprovalChecksToRead(records, stages))
        {
            try
            {
                approvals[id] = await gate.RunAsync(ct => connection.Approvals.GetAsync(connection.Project, id, ct), cancellationToken);
            }
            catch (AdoApiException)
            {
                // The deployment shows as failed until a later refresh reads the approval.
            }
        }

        return approvals;
    }

    /// <summary>
    /// One run as it is now, with its stages; null when Azure DevOps does not have it. The stages are read after the run, so one that was
    /// started again in between is seen by its attempt.
    /// </summary>
    public static async Task<DeployRunSnapshot?> RunAgainAsync(ActiveConnection connection, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var read = await connection.Builds.ListRunsByIdAsync(connection.Project, [id], cancellationToken);
        if (read.FirstOrDefault(b => b.Id == id) is not { } build)
        {
            return null;
        }

        var run = Map(build);
        if (run.IsDeleted)
        {
            return null;
        }

        var timeline = await connection.Builds.GetTimelineAsync(connection.Project, id, cancellationToken);
        return run with { Stages = DeploymentRules.Stages(timeline.Records, run.IsCompleted) };
    }

    /// <summary>Maps one run, without its stages.</summary>
    public static DeployRunSnapshot Map(Build build)
    {
        ArgumentNullException.ThrowIfNull(build);
        return new DeployRunSnapshot(
            build.Id,
            build.Definition?.Id ?? 0,
            build.Definition?.Name ?? "Pipeline",
            build.BuildNumber ?? build.Id.ToString(CultureInfo.InvariantCulture),
            PipelineRunRules.Map(build.Status),
            build.SourceBranch ?? string.Empty,
            string.IsNullOrWhiteSpace(build.SourceVersion) ? null : build.SourceVersion,
            build.QueueTime,
            build.FinishTime,
            build.LastChangedDate,
            build.Tags ?? [],
            Parameters(build),
            build.RequestedFor?.DisplayName ?? build.RequestedFor?.UniqueName ?? "someone",
            build.RequestedFor?.Id,
            build.RequestedFor?.Descriptor,
            build.Links?.Web?.Href);
    }

    // The redeploy sources: kept ones stay (a run's source never changes); the missing ones are read in one call. A failed
    // read leaves them unknown ("redeploy of 9071") until the next refresh tries again.
    private static async Task<(IReadOnlyList<SourceRunSnapshot> Sources, bool IsAll)> SourcesAsync(
        ActiveConnection connection,
        IReadOnlyList<DeployRunSnapshot> runs,
        IReadOnlyList<SourceRunSnapshot> kept,
        CancellationToken cancellationToken)
    {
        var settings = connection.Profile.Deployments;
        var wanted = runs
            .Where(r => r.Stages is not null)
            .Select(r => DeploymentRules.SourceRunOf(r, settings?.RedeployFor(r.DefinitionId)))
            .OfType<int>()
            .Where(id => runs.All(r => r.Id != id))
            .Distinct()
            .ToList();
        var keep = kept.Where(s => wanted.Contains(s.Id)).ToList();
        var missing = wanted.Where(id => keep.All(s => s.Id != id)).Order().ToList();
        if (missing.Count == 0)
        {
            return (keep, true);
        }

        try
        {
            var read = await connection.Builds.ListRunsByIdAsync(connection.Project, missing, cancellationToken);
            return (
            [
                .. keep,
                .. read.Where(b => missing.Contains(b.Id))
                    .Select(b => new SourceRunSnapshot(
                        b.Id,
                        b.Definition?.Id ?? 0,
                        b.SourceBranch ?? string.Empty,
                        string.IsNullOrWhiteSpace(b.SourceVersion) ? null : b.SourceVersion)),
            ], true);
        }
        catch (AdoApiException)
        {
            return (keep, false);
        }
    }

    // The template parameters as text; a parameter whose value is JSON null is left out (as if not sent).
    private static Dictionary<string, string> Parameters(Build build)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in build.TemplateParameters?.Keys ?? [])
        {
            if (!string.IsNullOrWhiteSpace(name) && build.GetTemplateParameter(name) is { } value)
            {
                parameters[name] = value;
            }
        }

        return parameters;
    }
}

/// <summary>The runs that pending approvals wait in and no list found.</summary>
internal sealed record WaitingRunsRead(IReadOnlyList<int> Ids);

/// <summary>The pending approvals were refused, or could not be read.</summary>
internal sealed record WaitingRunsNotRead;

/// <summary>What asking for the runs of the pending approvals came to.</summary>
internal union WaitingRuns(WaitingRunsRead, WaitingRunsNotRead);
