using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The query behind "Waiting for my approval" and, on the Deployments page, "Waiting for others". One call lists the project's pending approvals (at most
/// <see cref="ApprovalRules.ListTop"/>, with steps and my permissions); the ones waiting for me
/// (<see cref="ApprovalRules.IsMine"/>) are kept. With none, that is all. Else: one call reads their runs by id; one call
/// per pipeline reads its runs queued since the oldest waiting one (for newer runs); the timeline of each waiting run and
/// of up to <see cref="ApprovalRules.NewerRunsPerPipeline"/> newer runs per pipeline (the stage waiting, the run's stages,
/// and how far the newer runs got); and for an approval not seen before, its stage's check suite (the resource) and the
/// approval check's configuration (the timeout), which do not change and are kept after. At most
/// <see cref="RequestGate.PerRefresh"/> requests at a time. The other pending approvals come from the same list call and
/// cost nothing more until their group is open, when the same reads cover them. The list call, the runs by id and the
/// timelines go through an <see cref="ApprovalRound"/>: what the deploy targets read moments before is not read again.
/// </summary>
public static class LoadApprovals
{
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source("pipelines/approvals/pending");
    }

    /// <summary>The list with nothing read about the approvals that wait for others (home, and a closed group).</summary>
    public static Task<ApprovalList> RunAsync(ActiveConnection connection, ApprovalList? previous, CancellationToken cancellationToken) =>
        RunAsync(connection, previous, readOthers: false, cancellationToken);

    /// <param name="connection">The active connection.</param>
    /// <param name="previous">The last list read (or cached), whose resources and timeouts are kept; null for none.</param>
    /// <param name="readOthers">
    /// Whether to read the runs, stages and checks of the approvals that wait for others too (the Deployments page's group
    /// is open). Without it they cost nothing beyond the list call.
    /// </param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <param name="round">What the deploy targets read of the same approvals in this round; null reads all of it here.</param>
    public static async Task<ApprovalList> RunAsync(
        ActiveConnection connection,
        ApprovalList? previous,
        bool readOthers,
        CancellationToken cancellationToken,
        ApprovalRound? round = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var me = await connection.GetUserIdAsync(cancellationToken);
        round ??= new ApprovalRound(connection, TimeProvider.System);
        var pending = await round.PendingAsync(cancellationToken);
        var mine = WaitingLongest(pending.Where(a => ApprovalRules.IsMine(a, me)), ApprovalRules.MaxApprovals);
        var all = pending.Where(a => ApprovalRules.IsForOthers(a, me)).ToList();
        var others = WaitingLongest(all, ApprovalRules.MaxOtherApprovals);
        var capped = pending.Count >= ApprovalRules.ListTop;

        if (readOthers && others.Count > 0)
        {
            // Mine first, once; the others on their own, so that a failure there costs only the others. What both need
            // (a pipeline's runs, a timeline) is read once.
            var cache = new ReadCache { Round = round };
            var own = mine.Count == 0 ? [] : await MapAsync(connection, me, mine, previous, cancellationToken, cache: cache);
            try
            {
                var theirs = await MapAsync(connection, me, others, previous, cancellationToken, cache: cache);
                return new ApprovalList(own, theirs, all.Count, capped) { OthersRead = true };
            }
            catch (AdoApiException ex)
            {
                return new ApprovalList(own, Basic(me, others, previous, ApprovalReadState.Failed), all.Count, capped)
                {
                    OthersError = ConnectionErrors.Describe(ex),
                };
            }
        }

        var approvals = mine.Count == 0 ? [] : await MapAsync(connection, me, mine, previous, cancellationToken, cache: new ReadCache { Round = round });
        return new ApprovalList(approvals, Basic(me, others, previous, ApprovalReadState.Reading), all.Count, capped);
    }

    // The others as the list call alone says them, with what an earlier read knew about their run and stage.
    private static IReadOnlyList<ApprovalSnapshot> Basic(Guid me, IReadOnlyList<Approval> others, ApprovalList? previous, ApprovalReadState state)
    {
        var known = (previous?.Approvals ?? []).Concat(previous?.Others ?? [])
            .Where(a => a.Run is not null)
            .DistinctBy(a => a.Id)
            .ToDictionary(a => a.Id);
        return [.. others.Select(approval =>
        {
            var basic = Map(approval, me, null, null, null, null, null) with { Details = state };
            return known.TryGetValue(approval.Id, out var before)
                ? basic with
                {
                    Run = before.Run,
                    Stage = before.Stage,
                    StageRefName = before.StageRefName,
                    CheckSuiteId = before.CheckSuiteId,
                    Resource = before.Resource,
                    ResourceRead = before.ResourceRead,
                    ResourceType = before.ResourceType,
                    CheckConfigurationId = before.CheckConfigurationId,
                    TimeoutMinutes = before.TimeoutMinutes,
                    RequesterBlocked = before.RequesterBlocked,
                    Newer = before.Newer,
                }
                : basic;
        })];
    }

    private static List<Approval> WaitingLongest(IEnumerable<Approval> approvals, int max) =>
        approvals.OrderBy(a => a.CreatedOn ?? DateTimeOffset.MaxValue).ThenBy(a => a.Id).Take(max).ToList();

    /// <summary>Keeps the text of already enriched notifications and reads display details for new approvals only.</summary>
    internal static async Task<ApprovalList> ForNotificationsAsync(
        ActiveConnection connection,
        ApprovalList? previous,
        ApprovalList? foreground,
        CancellationToken cancellationToken)
    {
        var me = await connection.GetUserIdAsync(cancellationToken);
        var (mine, _) = await PendingForMeAsync(connection, me, cancellationToken);
        var known = (previous?.Approvals ?? []).Concat(foreground?.Approvals ?? [])
            .DistinctBy(a => a.Id)
            .ToDictionary(a => a.Id);
        var added = mine.Where(a => !known.ContainsKey(a.Id)).ToList();
        if (added.Count > 0)
        {
            foreach (var approval in await MapAsync(connection, me, added, null, cancellationToken, includeNewer: false))
            {
                known.Add(approval.Id, approval);
            }
        }

        return new ApprovalList([.. mine.Select(a => known[a.Id])]);
    }

    /// <summary>
    /// The approvals that wait for me, to look at and not to answer (the phone app): the list call, and for one not read in
    /// full before, its run, that run's timeline and its check suite. Neither newer runs nor the timeout are read, so
    /// <see cref="ApprovalSnapshot.Newer"/> and <see cref="ApprovalSnapshot.TimeoutMinutes"/> say nothing here.
    /// </summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="previous">The last list read this way; null for none.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    public static async Task<ApprovalList> MineToSeeAsync(ActiveConnection connection, ApprovalList? previous, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var me = await connection.GetUserIdAsync(cancellationToken);
        var (mine, isCapped) = await PendingForMeAsync(connection, me, cancellationToken);
        var known = (previous?.Approvals ?? []).Where(a => a.Details == ApprovalReadState.Read).ToDictionary(a => a.Id);
        var added = mine.Where(a => !known.ContainsKey(a.Id)).ToList();
        if (added.Count > 0)
        {
            foreach (var approval in await MapAsync(
                connection, me, added, null, cancellationToken, includeNewer: false, cache: new ReadCache { WithoutTimeout = true }))
            {
                known.Add(approval.Id, approval);
            }
        }

        return new ApprovalList([.. mine.Select(a => known[a.Id])], ListCapped: isCapped);
    }

    /// <summary>Which approvals wait now, and which of them for me: the list call alone (the phone app's run page).</summary>
    public static async Task<PendingApprovals> PendingAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var me = await connection.GetUserIdAsync(cancellationToken);
        return Of(await connection.Approvals.ListPendingAsync(connection.Project, ApprovalRules.ListTop, cancellationToken), me);
    }

    /// <summary>The same from the list <paramref name="round"/> read, which is read here when it did not.</summary>
    public static async Task<PendingApprovals> PendingAsync(ActiveConnection connection, ApprovalRound round, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(round);
        return Of(await round.PendingAsync(cancellationToken), await connection.GetUserIdAsync(cancellationToken));
    }

    private static PendingApprovals Of(IReadOnlyList<Approval> pending, Guid me) => new(
            pending.Where(a => ApprovalRules.IsMine(a, me)).DistinctBy(a => a.Id).ToDictionary(a => a.Id, a => a.CreatedOn),
            pending.Select(a => a.Id).ToHashSet(),
            pending.Count >= ApprovalRules.ListTop);

    private static async Task<(List<Approval> Mine, bool IsCapped)> PendingForMeAsync(ActiveConnection connection, Guid me, CancellationToken cancellationToken)
    {
        var pending = await connection.Approvals.ListPendingAsync(connection.Project, ApprovalRules.ListTop, cancellationToken);
        return (WaitingLongest(pending.Where(a => ApprovalRules.IsMine(a, me)), ApprovalRules.MaxApprovals), pending.Count >= ApprovalRules.ListTop);
    }

    /// <summary>
    /// One approval by id, for its tab beside the selection when the list of mine does not hold it (the side pane): the
    /// approval with its steps and my permissions (<c>GET {project}/_apis/pipelines/approvals/{id}?$expand=steps,permissions</c>),
    /// then what <see cref="RunAsync"/> reads for each approval: its run, the pipeline's newer runs, their timelines, its
    /// check suite and configuration. Six requests when no newer run is found, plus one timeline per newer run (at most 3).
    /// </summary>
    public static async Task<ApprovalSnapshot> ByIdAsync(
        ActiveConnection connection,
        Guid approvalId,
        CancellationToken cancellationToken,
        Dictionary<int, FinishedTimeline>? finishedTimelines = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var me = await connection.GetUserIdAsync(cancellationToken);
        var approval = await connection.Approvals.GetWithPermissionsAsync(connection.Project, approvalId, cancellationToken);
        var cache = new ReadCache { Finished = finishedTimelines ?? [] };
        var mapped = (await MapAsync(connection, me, [approval], null, cancellationToken, cache: cache))[0];
        foreach (var run in cache.Runs.Values.Concat(cache.PipelineRuns.Values.SelectMany(r => r.Runs)))
        {
            // Only a real answer is kept: a failed one is asked for again.
            if (run is { State: RunState.Completed, FinishedAt: { } finishedAt } && cache.Timelines.GetValueOrDefault(run.Id) is { } records)
            {
                cache.Finished[run.Id] = new FinishedTimeline(finishedAt, records);
            }
        }

        return mapped;
    }

    // The approvals' runs, each pipeline's newer runs, their timelines and the checks, then each approval mapped.
    private static async Task<IReadOnlyList<ApprovalSnapshot>> MapAsync(
        ActiveConnection connection,
        Guid me,
        IReadOnlyList<Approval> mine,
        ApprovalList? previous,
        CancellationToken cancellationToken,
        bool includeNewer = true,
        ReadCache? cache = null)
    {
        cache ??= new ReadCache();
        // The waiting runs, then each pipeline's runs queued since its oldest waiting run.
        var runIds = mine.Select(a => a.Pipeline?.Owner?.Id).OfType<int>().Distinct().ToList();
        var unknown = runIds.Where(id => !cache.Runs.ContainsKey(id)).ToList();
        if (unknown.Count > 0)
        {
            foreach (var run in (cache.Round is { } round
                ? await round.RunsAsync(unknown, cancellationToken)
                : await connection.Builds.ListRunsByIdAsync(connection.Project, unknown, cancellationToken)).Select(LoadPipelineRuns.Map))
            {
                cache.Runs[run.Id] = run;
            }
        }

        var waiting = runIds.Where(cache.Runs.ContainsKey).ToDictionary(id => id, id => cache.Runs[id]);
        var newer = new List<PipelineRunSnapshot>();
        foreach (var pipeline in waiting.Values.Where(r => includeNewer && r.QueuedAt is not null).GroupBy(r => r.PipelineId))
        {
            var oldest = pipeline.MinBy(r => r.QueuedAt)!;

            // Runs read since an earlier time hold these too: they come newest first.
            if (!cache.PipelineRuns.TryGetValue(pipeline.Key, out var read) || read.Since > oldest.QueuedAt)
            {
                var runs = await connection.Builds.ListPipelineRunsAsync(
                    connection.Project, pipeline.Key, oldest.QueuedAt!.Value, ApprovalRules.PipelineRunsTop, cancellationToken);
                read = (oldest.QueuedAt!.Value, [.. runs.Select(LoadPipelineRuns.Map)]);
                cache.PipelineRuns[pipeline.Key] = read;
            }

            newer.AddRange(read.Runs
                .Where(r => !waiting.ContainsKey(r.Id) && (r.QueuedAt > oldest.QueuedAt || (r.QueuedAt == oldest.QueuedAt && r.Id > oldest.Id)))
                .OrderByDescending(r => r.QueuedAt)
                .Take(ApprovalRules.NewerRunsPerPipeline));
        }

        foreach (var run in waiting.Values.Concat(newer))
        {
            // A rerun has the same id: only while the run is still finished, at the same time.
            if (run.State == RunState.Completed && cache.Finished.TryGetValue(run.Id, out var kept) && kept.FinishedAt == run.FinishedAt)
            {
                cache.Timelines.TryAdd(run.Id, kept.Records);
            }
        }

        using var gate = new RequestGate(RequestGate.PerRefresh);
        var fetched = await Task.WhenAll(waiting.Values.Concat(newer).Where(r => !cache.Timelines.ContainsKey(r.Id)).Select(async run =>
            (run.Id, Records: await gate.RunAsync(ct => TimelineAsync(connection, cache.Round, run, ct), cancellationToken))));
        foreach (var (id, records) in fetched)
        {
            cache.Timelines[id] = records;
        }

        var timelines = waiting.Values.Concat(newer).Select(r => r.Id).Distinct().ToDictionary(id => id, id => cache.Timelines[id]);
        var withStages = waiting.Values.Concat(newer)
            .Select(r => timelines[r.Id] is { } records ? r with { Stages = PipelineRunRules.Stages(records) } : r)
            .ToDictionary(r => r.Id);

        var knownChecks = (previous?.Approvals ?? []).Concat(previous?.Others ?? [])
            .Where(a => a.Resource is not null)
            .DistinctBy(a => a.Id)
            .ToDictionary(a => a.Id);
        var approvals = await Task.WhenAll(mine.Select(async approval =>
        {
            var run = approval.Pipeline?.Owner?.Id is { } runId ? withStages.GetValueOrDefault(runId) : null;
            var (stage, suite) = run is null ? (null, null) : WaitingStage(timelines[run.Id], approval.Id);
            var check = knownChecks.TryGetValue(approval.Id, out var before) && (before.ResourceRead || !ApprovalRules.IsForOthers(approval, me))
                ? new CheckFacts(before.Resource, before.ResourceType, before.CheckConfigurationId, before.TimeoutMinutes)
                : suite is { } suiteId
                    ? await gate.RunAsync(ct => CheckFactsAsync(connection, suiteId, approval.Id, !cache.WithoutTimeout, ct), cancellationToken)
                    : null;
            // Read in full: the run, its stage and resource, and every timeline the newer-run verdict rests on.
            var complete = run is not null && stage is not null && check?.Resource is not null && timelines[run.Id] is not null
                && newer.Where(r => r.PipelineId == run.PipelineId).All(r => timelines[r.Id] is not null);
            var resourceRead = before is { ResourceRead: true } || (check is not null && (before is null || ApprovalRules.IsForOthers(approval, me)));
            return Map(approval, me, run, stage, suite, check, run is null ? null : ApprovalRules.Newer(run, stage?.Identifier, stage?.Name, withStages.Values)) with
            {
                ResourceRead = resourceRead,
                Details = complete ? ApprovalReadState.Read : ApprovalReadState.Failed,
            };
        }));
        return approvals;
    }

    // What one refresh already read, so the read for the others repeats nothing of the read of mine.
    private sealed class ReadCache
    {
        public Dictionary<int, PipelineRunSnapshot> Runs { get; } = [];

        public Dictionary<int, (DateTimeOffset Since, IReadOnlyList<PipelineRunSnapshot> Runs)> PipelineRuns { get; } = [];

        public Dictionary<int, IReadOnlyList<TimelineRecord>?> Timelines { get; } = [];

        public Dictionary<int, FinishedTimeline> Finished { get; init; } = [];

        /// <summary>What the deploy targets read too; null for a read of its own (one approval by id, the notifications).</summary>
        public ApprovalRound? Round { get; init; }

        /// <summary>The checks' configurations, which hold only the timeout, are not read.</summary>
        public bool WithoutTimeout { get; init; }
    }

    /// <summary>One approval as the slice keeps it.</summary>
    public static ApprovalSnapshot Map(
        Approval approval,
        Guid me,
        PipelineRunSnapshot? run,
        TimelineRecord? stage,
        Guid? checkSuiteId,
        CheckFacts? check,
        NewerRunSnapshot? newer)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var blocked = approval.BlockedApprovers ?? [];
        var forOthers = ApprovalRules.IsForOthers(approval, me);
        return new ApprovalSnapshot(
            approval.Id,
            PipelineRunRules.Map(approval.Status),
            approval.CreatedOn,
            run,
            approval.Pipeline?.Name ?? "Pipeline",
            stage?.Name ?? stage?.Identifier,
            stage?.Identifier ?? stage?.Name,
            checkSuiteId,
            check?.Resource,
            check?.ResourceType,
            check?.ConfigurationId,
            check?.TimeoutMinutes,
            approval.MinRequiredApprovers,
            approval.ExecutionOrder == ApprovalExecutionOrder.InSequence,
            string.IsNullOrWhiteSpace(approval.Instructions) ? null : approval.Instructions.Trim(),
            [.. blocked.Select(b => b.DisplayName ?? b.UniqueName ?? "someone")],
            run?.RequestedForId is { } requester && blocked.Any(b => string.Equals(b.Id, requester, StringComparison.OrdinalIgnoreCase)),
            PipelineRunRules.Approvers(approval),
            forOthers ? ApprovalRules.CanApproveForOthers(approval, me) : ApprovalRules.CanAnswer(approval),
            ApprovalRules.IsBlocked(approval, me),
            ApprovalRules.MyAnswer(approval, me),
            newer)
        {
            ForOthers = forOthers,
            RunId = approval.Pipeline?.Owner?.Id,
        };
    }

    /// <summary>
    /// The stage an approval waits at, and its check suite: the timeline's <c>Checkpoint.Approval</c> record with the
    /// approval's id, its nearest <c>Checkpoint</c> ancestor (the suite) and the stage it belongs to
    /// (<see cref="TimelineIndex.StageOf"/>: its <c>Stage</c> ancestor, else the stage it names). None of these links is
    /// documented. Nulls when the timeline does not hold it.
    /// </summary>
    public static (TimelineRecord? Stage, Guid? CheckSuite) WaitingStage(IReadOnlyList<TimelineRecord>? records, Guid approvalId)
    {
        var timeline = new TimelineIndex(records);
        if (timeline.Records.FirstOrDefault(r => r.Id == approvalId) is not { } check)
        {
            return (null, null);
        }

        var suite = timeline.WithAncestors(check).Skip(1).FirstOrDefault(TimelineIndex.IsCheckSuite);
        return (timeline.StageOf(check), suite?.Id);
    }

    // A failed timeline leaves the run without stages; the rest of the refresh stands.
    private static async Task<IReadOnlyList<TimelineRecord>?> TimelineAsync(ActiveConnection connection, ApprovalRound? round, PipelineRunSnapshot run, CancellationToken cancellationToken)
    {
        try
        {
            return (round is null
                ? await connection.Builds.GetTimelineAsync(connection.Project, run.Id, cancellationToken)
                : await round.TimelineAsync(run.Id, run.State == RunState.Completed, cancellationToken)).Records ?? [];
        }
        catch (AdoApiException)
        {
            return null;
        }
    }

    // The resource from the stage's check suite (the approval's own check run, else the first approval check), then the
    // timeout from its configuration. A failure leaves them unknown, to be read again on the next refresh.
    private static async Task<CheckFacts?> CheckFactsAsync(
        ActiveConnection connection, Guid suiteId, Guid approvalId, bool withTimeout, CancellationToken cancellationToken)
    {
        try
        {
            var suite = await connection.Approvals.GetCheckSuiteAsync(connection.Project, suiteId, cancellationToken);
            var runs = suite.CheckRuns ?? [];
            var own = runs.FirstOrDefault(r => r.Id == approvalId)
                ?? runs.FirstOrDefault(r => string.Equals(r.CheckConfigurationRef?.Type?.Name, "Approval", StringComparison.OrdinalIgnoreCase));
            if (own?.CheckConfigurationRef is not { } configuration)
            {
                return null;
            }

            int? timeout = null;
            try
            {
                timeout = withTimeout
                    ? (await connection.Approvals.GetCheckConfigurationAsync(connection.Project, configuration.Id, cancellationToken)).Timeout
                    : null;
            }
            catch (AdoApiException)
            {
                // The timeout stays unknown; the resource is still worth showing.
            }

            var resource = configuration.Resource;
            return new CheckFacts(resource?.Name ?? resource?.Id ?? "a resource", resource?.Type, configuration.Id, timeout);
        }
        catch (AdoApiException)
        {
            return null;
        }
    }
}

/// <summary>The timeline of a run that had finished at <paramref name="FinishedAt"/>.</summary>
public sealed record FinishedTimeline(DateTimeOffset FinishedAt, IReadOnlyList<TimelineRecord> Records);

/// <summary>What an approval's check says about it: the resource, and the timeout of its configuration.</summary>
/// <param name="Resource">The resource's name.</param>
/// <param name="ResourceType">Its type as sent.</param>
/// <param name="ConfigurationId">The check configuration.</param>
/// <param name="TimeoutMinutes">The timeout in minutes; null when not given or not read.</param>
public sealed record CheckFacts(string? Resource, string? ResourceType, int? ConfigurationId, int? TimeoutMinutes);
