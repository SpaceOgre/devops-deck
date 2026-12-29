using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The two queries behind the pull request lists, across every repository of the connection's project:
/// "created by me" and "I review" (split into needs my review and other). Each makes the list calls first, then,
/// for the rows that are shown, three detail calls per pull request (threads, statuses, policy evaluations), at
/// most <see cref="RequestGate.PerRefresh"/> at a time and once per pull request per refresh; of my own, only what can have
/// changed when the caller keeps what it read (<see cref="PullRequestDetailReads"/>).
/// </summary>
public static class LoadPullRequests
{
    /// <summary>The most pull requests per list that get detail calls; the rest show without checks and comments.</summary>
    public const int MaxDetailedRows = 50;

    /// <summary>
    /// The most pull requests All active reads: three pages of the list (<c>$top=100</c>), then "Showing the first 300".
    /// </summary>
    public const int MaxAllActive = 300;

    /// <summary>What is said above a list of All active that stopped at <see cref="MaxAllActive"/>.</summary>
    public static string AllActiveCutWords { get; } = $"Showing the first {MaxAllActive.ToString(System.Globalization.CultureInfo.InvariantCulture)}, newest first.";

    /// <summary>The list endpoint cuts descriptions at this many characters.</summary>
    public const int ListDescriptionLimit = 400;

    /// <summary>
    /// The details of one pull request the list did not load (Other, or past <see cref="MaxDetailedRows"/>), when it is
    /// selected: the pull request itself (whole description, reviewers), its threads, statuses and policy evaluations,
    /// mapped as the list maps its detailed rows, and the threads people wrote (the detail pane's comments, so they are not
    /// read twice). Four requests.
    /// </summary>
    public static async Task<PullRequestDetails> DetailsAsync(ActiveConnection connection, PullRequestSnapshot row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(row);
        var read = ReadMarks.Take();
        var posted = PostedStatuses.For(connection);
        using var gathering = posted.Gather();
        var me = await connection.GetUserIdAsync(cancellationToken);
        var pr = connection.Git.GetPullRequestAsync(connection.Project, row.Id, cancellationToken);
        var threads = connection.Git.ListThreadsAsync(connection.Project, row.RepositoryId, row.Id, cancellationToken);
        var statuses = PostedStatuses.ReadAsync(connection, row.RepositoryId, row.Id, cancellationToken);
        var evaluations = connection.Git.ListPolicyEvaluationsAsync(connection.Project, connection.ProjectId, row.Id, cancellationToken);
        await Task.WhenAll(pr, threads, statuses, evaluations);
        var snapshot = Map(await pr, row.Group, me, new(await threads, await statuses, await evaluations), connection.Profile.MergeQueue);
        if (snapshot.State != PullRequestState.Active)
        {
            posted.Forget(row.Id);
        }

        if (snapshot.RepositoryDefaultBranch is null)
        {
            snapshot = snapshot with { RepositoryDefaultBranch = row.RepositoryDefaultBranch };
        }

        // A pull request read by id carries no labels: keep what the list said about the priority label.
        if (snapshot.MergeQueue is { HasPriorityLabel: null } queue)
        {
            snapshot = snapshot with
            {
                MergeQueue = queue with
                {
                    HasPriorityLabel = row.MergeQueue?.HasPriorityLabel
                        ?? (row.Tags is null ? null : MergeQueueStatus.HasLabel(row.Tags, connection.Profile.MergeQueue?.PriorityLabel)),
                },
            };
        }

        return new PullRequestDetails(snapshot with { CompletionReadById = true }, PullRequestRules.Threads(await threads), read);
    }

    /// <summary>
    /// One pull request by id, for its tab beside the selection when no list holds it (the side pane): the pull request
    /// (<c>GET {project}/_apis/git/pullrequests/{id}</c>, found in any repository of the project),
    /// then its threads, statuses and policy evaluations (the first two need its repository), mapped as <see cref="DetailsAsync"/> maps a
    /// selected row (group <see cref="PullRequestGroup.Other"/>). Four requests, the pull request read once; five with a
    /// merge queue priority label in the profile, when the answer has no labels (its labels, so the priority is known).
    /// </summary>
    public static async Task<PullRequestDetails> ByIdAsync(ActiveConnection connection, int pullRequestId, CancellationToken cancellationToken) =>
        (await ReadByIdAsync(connection, pullRequestId, cancellationToken)).Details;

    /// <summary>As <see cref="ByIdAsync"/>, with what was read, so that it can be shown in the lists too.</summary>
    internal static async Task<PullRequestById> ReadByIdAsync(ActiveConnection connection, int pullRequestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var read = ReadMarks.Take();
        var posted = PostedStatuses.For(connection);
        using var gathering = posted.Gather();
        var me = await connection.GetUserIdAsync(cancellationToken);
        var pr = await connection.Git.GetPullRequestAsync(connection.Project, pullRequestId, cancellationToken);
        var repository = pr.Repository?.Id ?? Guid.Empty;
        var evaluations = connection.Git.ListPolicyEvaluationsAsync(connection.Project, connection.ProjectId, pullRequestId, cancellationToken);
        var threads = connection.Git.ListThreadsAsync(connection.Project, repository, pullRequestId, cancellationToken);
        var statuses = PostedStatuses.ReadAsync(connection, repository, pullRequestId, cancellationToken);

        // A pull request read by id carries no labels: with a priority label in the profile they are read here (the pane
        // would read them for its tags anyway), so the queue's priority is known.
        var labels = string.IsNullOrWhiteSpace(connection.Profile.MergeQueue?.PriorityLabel) || pr.Labels is not null
            ? Task.FromResult(pr.Labels)
            : ReadLabelsAsync(connection, repository, pullRequestId, cancellationToken);
        await Task.WhenAll(evaluations, threads, statuses, labels);
        pr = pr with { Labels = await labels };
        if (pr.Status is PullRequestStatus.Completed or PullRequestStatus.Abandoned)
        {
            posted.Forget(pullRequestId);
        }

        return new PullRequestById(pr, new(await threads, await statuses, await evaluations), me, connection.Profile.MergeQueue, read);
    }

    private static async Task<IReadOnlyList<WebApiTagDefinition>?> ReadLabelsAsync(
        ActiveConnection connection, Guid repository, int pullRequestId, CancellationToken cancellationToken) =>
        await connection.Git.ListLabelsAsync(connection.Project, repository, pullRequestId, cancellationToken);

    /// <summary>
    /// <paramref name="row"/> with what its branch policies say for auto-complete (the merge strategies) read now,
    /// in one request, when the list kept them from an earlier read, or they were never read, or failed: not read is not "no
    /// policy". Else as it is.
    /// </summary>
    internal static async Task<PullRequestSnapshot> WithPoliciesReadAsync(ActiveConnection connection, PullRequestSnapshot row, CancellationToken cancellationToken)
    {
        if (row is { DetailsReadAt: null, VotePolicies: not null })
        {
            return row;
        }

        var evaluations = await connection.Git.ListPolicyEvaluationsAsync(connection.Project, connection.ProjectId, row.Id, cancellationToken);
        return row with
        {
            MergePolicy = MergeStrategyRules.FindPolicy(evaluations),
            VotePolicies = ApprovalCountRules.Policies(evaluations, await connection.GetUserIdAsync(cancellationToken), ApprovalCountRules.PeopleOf(row)),
        };
    }

    /// <summary>
    /// The active labels (tags) of one pull request (<c>GET …/pullRequests/{id}/labels</c>), for the selected row when its
    /// snapshot has none because the list's answer left them out. One request.
    /// </summary>
    public static async Task<IReadOnlyList<string>> TagsAsync(ActiveConnection connection, PullRequestSnapshot row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(row);
        return PullRequestRules.Tags(await connection.Git.ListLabelsAsync(connection.Project, row.RepositoryId, row.Id, cancellationToken));
    }

    /// <summary>
    /// Part of the key of each list that holds queue statuses (<see cref="MergeQueuePlace"/>), raised when what one means
    /// changes: a list cached before is then read again, not shown.
    /// </summary>
    private const string ListVersion = "v2";

    public static string CreatedByMeKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source($"git/pullrequests/{ListVersion}/created-by-me");
    }

    public static string ReviewingKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source($"git/pullrequests/{ListVersion}/reviewing");
    }

    public static string AllActiveKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source("git/pullrequests/active");
    }

    /// <summary>
    /// Every active pull request in the project ("All active"), newest first, at most <see cref="MaxAllActive"/>: one list
    /// call per 100 (<c>$top</c>/<c>$skip</c>), so at most 3, and no detail calls. A row loads its checks, comments and
    /// policies when it is selected, as an Other row does (<see cref="DetailsAsync"/>).
    /// </summary>
    public static Task<PullRequestList> AllActiveAsync(ActiveConnection connection, CancellationToken cancellationToken) =>
        AllActiveAsync(connection, null, cancellationToken);

    /// <summary>
    /// <see cref="AllActiveAsync(ActiveConnection, CancellationToken)"/>, with each repository's default branch from
    /// <paramref name="defaults"/> (none read when null: the rows fall back to "not <c>main</c>").
    /// </summary>
    public static async Task<PullRequestList> AllActiveAsync(ActiveConnection connection, RepositoryDefaultBranches? defaults, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var posted = PostedStatuses.For(connection);
        using var gathering = posted.Gather();
        var me = await connection.GetUserIdAsync(cancellationToken);
        var mark = posted.Mark();
        var prs = await connection.Git.ListActivePullRequestsAsync(connection.Project, cancellationToken: cancellationToken)
            .Take(MaxAllActive)
            .ToListAsync(cancellationToken);
        posted.Listed(prs.Select(pr => pr.PullRequestId), mark, prs.Count < MaxAllActive ? PostedListing.All : PostedListing.Some);
        var branches = await DefaultBranchesAsync(defaults, prs, cancellationToken);
        var items = prs
            .DistinctBy(pr => pr.PullRequestId)
            .OrderByDescending(pr => pr.CreationDate ?? DateTimeOffset.MinValue)
            .ThenByDescending(pr => pr.PullRequestId)
            .Select(pr => Map(pr, PullRequestGroup.AllActive, me, null, connection.Profile.MergeQueue, DefaultBranchOf(branches, pr)))
            .ToList();
        return new PullRequestList(items, prs.Count >= MaxAllActive);
    }

    /// <summary>How far back the "Abandoned" group reaches: pull requests closed (abandoned) in the last 30 days.</summary>
    public static readonly TimeSpan AbandonedWindow = TimeSpan.FromDays(30);

    /// <summary>
    /// The most abandoned pull requests one list call returns (<c>$top</c>): one page, so one request per call. A call that
    /// returns this many may have left older ones out (<see cref="PullRequestList.MayHaveMore"/>).
    /// </summary>
    public const int MaxAbandoned = 100;

    /// <summary>The key of an abandoned list (<see cref="AbandonedAsync"/>) in the snapshot store: mine or the project's.</summary>
    public static string AbandonedKey(ActiveConnection connection, bool wholeProject)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source(wholeProject ? "git/pullrequests/abandoned/project" : "git/pullrequests/abandoned/mine");
    }

    /// <summary>
    /// The pull requests abandoned in the last <see cref="AbandonedWindow"/> before <paramref name="now"/>, newest closed
    /// first, as rows of <see cref="PullRequestGroup.Abandoned"/> without details (a selected row loads its own, as an Other
    /// row does). Mine (<paramref name="wholeProject"/> false): two list calls, the ones I created and the ones I am a
    /// reviewer on; the whole project: one call. Each asks for status abandoned closed after the window's start
    /// (<see cref="GitClient.ListAbandonedPullRequestsAsync"/>) and takes one page of at most <see cref="MaxAbandoned"/>;
    /// rows whose closed date is known and older than the window are dropped here as well, in case the server does not
    /// filter by it. <see cref="PullRequestList.MayHaveMore"/> when a call came back full.
    /// </summary>
    public static async Task<PullRequestList> AbandonedAsync(
        ActiveConnection connection,
        bool wholeProject,
        DateTimeOffset now,
        RepositoryDefaultBranches? defaults,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var me = await connection.GetUserIdAsync(cancellationToken);
        var after = now - AbandonedWindow;
        List<List<GitPullRequest>> pages;
        if (wholeProject)
        {
            pages = [await connection.Git.ListAbandonedPullRequestsAsync(connection.Project, after, cancellationToken: cancellationToken)
                .Take(MaxAbandoned).ToListAsync(cancellationToken)];
        }
        else
        {
            var created = connection.Git.ListAbandonedPullRequestsAsync(connection.Project, after, creatorId: me, cancellationToken: cancellationToken)
                .Take(MaxAbandoned).ToListAsync(cancellationToken).AsTask();
            var reviewed = connection.Git.ListAbandonedPullRequestsAsync(connection.Project, after, reviewerId: me, cancellationToken: cancellationToken)
                .Take(MaxAbandoned).ToListAsync(cancellationToken).AsTask();
            await Task.WhenAll(created, reviewed);
            pages = [await created, await reviewed];
        }

        var prs = pages.SelectMany(p => p)
            .Where(pr => pr.ClosedDate is not { } closed || closed >= after)
            .DistinctBy(pr => pr.PullRequestId)
            .ToList();
        var branches = await DefaultBranchesAsync(defaults, prs, cancellationToken);
        var items = prs
            .OrderByDescending(pr => pr.ClosedDate ?? pr.CreationDate ?? DateTimeOffset.MinValue)
            .ThenByDescending(pr => pr.PullRequestId)
            .Select(pr => Map(pr, PullRequestGroup.Abandoned, me, null, connection.Profile.MergeQueue, DefaultBranchOf(branches, pr)))
            .ToList();
        return new PullRequestList(items, pages.Any(p => p.Count >= MaxAbandoned));
    }

    /// <summary>The key of the merge queue's list (<see cref="MergeQueueAsync"/>) in the snapshot store.</summary>
    public static string MergeQueueKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source($"git/pullrequests/{ListVersion}/merge-queue");
    }

    /// <summary>How a <see cref="PullRequestList"/> is cached: for a slice that keeps one of its own (the merge queue).</summary>
    public static System.Text.Json.Serialization.Metadata.JsonTypeInfo<PullRequestList> ListType => PullRequestsJsonContext.Default.PullRequestList;

    /// <summary>
    /// The pull requests in the merge queue, for the Merge queue page: the project's active pull requests (as All active:
    /// 1 to 3 list calls, at most <see cref="MaxAllActive"/>), of which those published with auto-complete set are in the
    /// queue (<see cref="MergeQueueState.IsQueuedByAutoComplete"/>); for each of those its statuses (one call each, at most
    /// <see cref="RequestGate.PerRefresh"/> at a time), then, unless <paramref name="joined"/> knows it under the same key
    /// (<see cref="MergeQueueJoinTimes.KeyOf"/>) and the queue has not said left or removed, its threads for when it joined
    /// (one call). A pull request whose reads fail
    /// keeps its row with what is not known (<see cref="MergeQueuePlace.ReadFailed"/>); only when every one's statuses
    /// fail does the refresh fail. No policies: a selected row loads its details as an All active row does. Empty, with no
    /// request, when the profile has no status context.
    /// </summary>
    public static async Task<PullRequestList> MergeQueueAsync(
        ActiveConnection connection,
        RepositoryDefaultBranches? defaults,
        MergeQueueJoinTimes? joined,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var queueContext = connection.Profile.MergeQueue?.StatusContext;
        if (string.IsNullOrWhiteSpace(queueContext))
        {
            return new PullRequestList([]);
        }

        var posted = PostedStatuses.For(connection);
        using var gathering = posted.Gather();
        var me = await connection.GetUserIdAsync(cancellationToken);
        var mark = posted.Mark();
        var prs = await connection.Git.ListActivePullRequestsAsync(connection.Project, cancellationToken: cancellationToken)
            .Take(MaxAllActive)
            .ToListAsync(cancellationToken);
        posted.Listed(prs.Select(pr => pr.PullRequestId), mark, prs.Count < MaxAllActive ? PostedListing.All : PostedListing.Some);
        var queued = prs
            .Where(pr => pr.Repository is not null && !pr.IsDraft && pr.AutoCompleteSetBy is { } setBy && !PersonKey.IsSame(setBy.Id, Guid.Empty))
            .DistinctBy(pr => pr.PullRequestId)
            .ToList();
        joined?.Retain(queued.Select(pr => pr.PullRequestId));
        var branches = await DefaultBranchesAsync(defaults, queued, cancellationToken);
        using var gate = new RequestGate(RequestGate.PerRefresh);
        var reads = await Task.WhenAll(queued.Select(pr => ReadQueuedAsync(connection, pr, joined, gate, queueContext, cancellationToken)));
        if (reads.Length > 0 && reads.All(r => r.StatusesError is not null))
        {
            // Every statuses read failed (signed out, no access, offline): the refresh fails as a whole and says why.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(reads[0].StatusesError!);
        }

        var snapshots = reads.Select(read =>
        {
            var pr = read.PullRequest;
            var snapshot = Map(pr, PullRequestGroup.AllActive, me, new(null, read.Statuses ?? [], null), connection.Profile.MergeQueue, DefaultBranchOf(branches, pr));
            var queue = read.Statuses is null
                ? MergeQueueStatus.NotRead with { HasPriorityLabel = snapshot.MergeQueue?.HasPriorityLabel, PriorityLabelId = snapshot.MergeQueue?.PriorityLabelId }
                : snapshot.MergeQueue!;
            return snapshot with { MergeQueue = queue with { Joined = read.Joined, ReadFailed = read.StatusesError is not null || read.ThreadsFailed } };
        });
        var lookedAt = new PullRequestsLookedAt(prs.Count, prs.Select(pr => pr.Repository?.Id).Where(id => id is not null).Distinct().Count());
        return new PullRequestList([.. snapshots.Where(s => MergeQueueState.Of(s) is { IsInQueue: true })], prs.Count >= MaxAllActive, lookedAt);
    }

    // One queued pull request's reads: its statuses, then (unless known under the same key) its threads. A failed read is
    // kept as not known, never thrown: one pull request the token cannot read does not empty the page.
    private static async Task<QueuedRead> ReadQueuedAsync(
        ActiveConnection connection,
        GitPullRequest pr,
        MergeQueueJoinTimes? joined,
        RequestGate gate,
        string queueContext,
        CancellationToken cancellationToken)
    {
        var repository = pr.Repository!.Id;
        IReadOnlyList<GitPullRequestStatus> statuses;
        try
        {
            statuses = await gate.RunAsync(ct => PostedStatuses.ReadAsync(connection, repository, pr.PullRequestId, ct), cancellationToken);
        }
        catch (AdoApiException ex)
        {
            return new QueuedRead(pr, null, ex, null, false);
        }

        var latest = statuses.Where(s => MergeQueueStatus.IsQueueContext(s.Context, queueContext)).MaxBy(s => s.Id)?.Id;
        var key = MergeQueueJoinTimes.KeyOf(pr, latest);

        // A last word of left or removed is compared with when auto-complete was set, and setting it again does not change
        // the key: read each time, so that one put back is not taken for removed.
        var isOut = MergeQueueStatus.Find(statuses, connection.Profile.MergeQueue) is { Kind: MergeQueueStatusKind.Removed or MergeQueueStatusKind.NotInQueue };
        if (!isOut && joined is not null && joined.TryGet(pr.PullRequestId, key, out var known))
        {
            return new QueuedRead(pr, statuses, null, known, false);
        }

        try
        {
            var threads = await gate.RunAsync(ct => connection.Git.ListThreadsAsync(connection.Project, repository, pr.PullRequestId, ct), cancellationToken);
            var at = MergeQueueJoinTimes.JoinedFrom(threads);
            joined?.Set(pr.PullRequestId, key, at);
            return new QueuedRead(pr, statuses, null, at, false);
        }
        catch (AdoApiException)
        {
            // Not kept: read again on the next refresh.
            return new QueuedRead(pr, statuses, null, null, true);
        }
    }

    private sealed record QueuedRead(
        GitPullRequest PullRequest,
        IReadOnlyList<GitPullRequestStatus>? Statuses,
        AdoApiException? StatusesError,
        DateTimeOffset? Joined,
        bool ThreadsFailed);

    /// <summary>The active pull requests I opened, newest first, all with details.</summary>
    public static Task<PullRequestList> CreatedByMeAsync(ActiveConnection connection, CancellationToken cancellationToken) =>
        CreatedByMeAsync(connection, null, cancellationToken);

    /// <summary>The active pull requests I opened, with each repository's default branch from <paramref name="defaults"/>.</summary>
    public static Task<PullRequestList> CreatedByMeAsync(ActiveConnection connection, RepositoryDefaultBranches? defaults, CancellationToken cancellationToken) =>
        CreatedByMeAsync(connection, defaults, notificationOnly: false, cancellationToken);

    /// <param name="connection">The active connection.</param>
    /// <param name="defaults">Each repository's default branch; none read when null.</param>
    /// <param name="notificationOnly">Reads only the threads, for a hidden window's notifications.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <param name="kept">What earlier refreshes read and this one need not read again; null reads every row's details.</param>
    internal static async Task<PullRequestList> CreatedByMeAsync(
        ActiveConnection connection, RepositoryDefaultBranches? defaults, bool notificationOnly, CancellationToken cancellationToken, PullRequestDetailReads? kept = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var posted = PostedStatuses.For(connection);
        using var gathering = posted.Gather();
        var me = await connection.GetUserIdAsync(cancellationToken);
        var mark = posted.Mark();
        var prs = await connection.Git.ListActivePullRequestsAsync(connection.Project, creatorId: me, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        posted.Listed(prs.Select(pr => pr.PullRequestId), mark, PostedListing.Mine);
        var rows = prs.Select(pr => (pr, PullRequestGroup.CreatedByMe)).ToList();
        kept?.Retain(prs.Select(pr => pr.PullRequestId).ToHashSet());
        return await WithDetailsAsync(connection, me, rows, await DefaultBranchesAsync(defaults, prs, cancellationToken), notificationOnly, cancellationToken, kept);
    }

    /// <summary>
    /// The active pull requests I review (not my own), newest first: those that need my review get details; drafts
    /// and those I already voted on go to <see cref="PullRequestGroup.Other"/>, without detail calls.
    /// </summary>
    public static Task<PullRequestList> ReviewingAsync(ActiveConnection connection, CancellationToken cancellationToken) =>
        ReviewingAsync(connection, null, cancellationToken);

    /// <summary>The active pull requests I review, with each repository's default branch from <paramref name="defaults"/>.</summary>
    public static Task<PullRequestList> ReviewingAsync(ActiveConnection connection, RepositoryDefaultBranches? defaults, CancellationToken cancellationToken) =>
        ReviewingAsync(connection, defaults, notificationOnly: false, cancellationToken);

    internal static async Task<PullRequestList> ReviewingAsync(ActiveConnection connection, RepositoryDefaultBranches? defaults, bool notificationOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var posted = PostedStatuses.For(connection);
        using var gathering = posted.Gather();
        var me = await connection.GetUserIdAsync(cancellationToken);
        var mark = posted.Mark();
        var prs = await connection.Git.ListActivePullRequestsAsync(connection.Project, reviewerId: me, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        posted.Listed(prs.Select(pr => pr.PullRequestId), mark, PostedListing.Some);
        var rows = prs
            .Where(pr => !PersonKey.IsSame(pr.CreatedBy?.Id, me))
            .Select(pr => (pr, PullRequestRules.ReviewGroup(pr.IsDraft, pr.Reviewers ?? [], me)))
            .ToList();
        return await WithDetailsAsync(connection, me, rows, await DefaultBranchesAsync(defaults, prs, cancellationToken), notificationOnly, cancellationToken);
    }

    /// <summary>What was read of one pull request beside itself; null is "not read".</summary>
    public sealed record Reads(
        IReadOnlyList<GitPullRequestCommentThread>? Threads,
        IReadOnlyList<GitPullRequestStatus>? Statuses,
        IReadOnlyList<PolicyEvaluationRecord>? Evaluations);

    /// <summary>
    /// Maps one pull request with what was read of it (<paramref name="reads"/>, null when nothing was) and the profile's
    /// merge queue (<paramref name="queue"/>, null when there is none or the caller does not need its place).
    /// </summary>
    public static PullRequestSnapshot Map(
        GitPullRequest pr,
        PullRequestGroup group,
        Guid me,
        Reads? reads = null,
        MergeQueueSettings? queue = null,
        string? defaultBranch = null)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var (threads, statuses, evaluations) = reads ?? new(null, null, null);
        var reviewers = pr.Reviewers ?? [];
        var loaded = threads is not null && statuses is not null && evaluations is not null;
        var evaluatedChecks = loaded ? PullRequestRules.Checks(evaluations!, statuses!, queue?.StatusContext, reviewers,
            includeAutoCompleteOnlyChecks: true) : [];
        var checks = evaluatedChecks.Where(c => !c.OnlyWhenAutoCompleteWaits).ToArray();
        var review = PullRequestRules.ReviewWait(reviewers, evaluations);
        return new PullRequestSnapshot(
            pr.PullRequestId,
            group,
            pr.Title ?? $"Pull request {pr.PullRequestId}",
            pr.Repository?.Id ?? Guid.Empty,
            pr.Repository?.Name ?? string.Empty,
            pr.Repository?.WebUrl,
            pr.CreatedBy?.DisplayName ?? pr.CreatedBy?.UniqueName ?? "someone",
            PersonKey.IsSame(pr.CreatedBy?.Id, me),
            PullRequestRules.BranchName(pr.SourceRefName),
            PullRequestRules.BranchName(pr.TargetRefName),
            pr.CreationDate,
            pr.IsDraft,
            PullRequestRules.MyVote(reviewers, me),
            [.. reviewers
                .OrderByDescending(r => r.IsRequired)
                .ThenBy(r => r.IsContainer)
                .Select(r => new ReviewerSnapshot(r.DisplayName ?? r.UniqueName ?? "someone", r.Vote, r.IsRequired, r.IsContainer, PersonKey.IsSame(r.Id, me), r.Id, r.Descriptor, r.IsFlagged == true, r.HasDeclined))],
            review.State,
            checks,
            PullRequestRules.ChecksSummary(checks),
            threads is null ? null : PullRequestRules.UnresolvedComments(threads),
            pr.AutoCompleteSetBy is { } setBy && !PersonKey.IsSame(setBy.Id, Guid.Empty) ? setBy.DisplayName ?? "someone" : null,
            pr.MergeStatus == PullRequestMergeStatus.Conflicts,
            statuses is null ? null : MergeQueueStatus.Find(statuses, queue) is { } place
                ? place with
                {
                    HasPriorityLabel = pr.Labels is null ? null : MergeQueueStatus.HasLabel(PullRequestRules.Tags(pr.Labels), queue?.PriorityLabel),
                    PriorityLabelId = MergeQueueStatus.LabelId(pr.Labels, queue?.PriorityLabel),
                }
                : null,
            pr.Description ?? string.Empty,
            pr.CompletionOptions is { } options
                ? CompletionSettings.From(options)
                : null,
            loaded,
            evaluations is null ? null : MergeStrategyRules.FindPolicy(evaluations),
            pr.Labels is null ? null : PullRequestRules.Tags(pr.Labels),
            pr.CreatedBy?.Id,
            pr.AutoCompleteSetBy?.Id,
            pr.CreatedBy?.Descriptor,
            pr.AutoCompleteSetBy?.Descriptor,
            pr.Repository?.DefaultBranch is { Length: > 0 } listed ? PullRequestRules.BranchName(listed) : defaultBranch,
            threads is not null && PersonKey.IsSame(pr.CreatedBy?.Id, me) ? PullRequestRules.OthersComments(threads, me) : null,
            PullRequestRules.StateOf(pr.Status),
            evaluations is null ? null : PullRequestRules.ReviewerPolicies(evaluations, reviewers),
            review.WaitingFor)
        {
            ClosedAt = pr.ClosedDate,
            VotePolicies = evaluations is null ? null : ApprovalCountRules.Policies(evaluations, me, reviewers.Where(r => !r.IsContainer).Select(r => r.Id)),
            SourceCommit = pr.LastMergeSourceCommit?.CommitId,
            MergeCommit = pr.Status == PullRequestStatus.Completed ? pr.LastMergeCommit?.CommitId : null,
            IsFromFork = pr.ForkSource is not null,
            IsConfirmedActive = pr.Status == PullRequestStatus.Active,
            AutoCompleteOnlyChecks = [.. evaluatedChecks.Where(c => c.OnlyWhenAutoCompleteWaits)],
            MergesCleanly = pr.MergeStatus switch
            {
                PullRequestMergeStatus.Succeeded => true,
                PullRequestMergeStatus.Conflicts => false,
                // Azure DevOps's enum: queued, not set or newer says neither yes nor no.
                _ => null,
            },
        };
    }

    private static async Task<IReadOnlyDictionary<Guid, string>> DefaultBranchesAsync(
        RepositoryDefaultBranches? defaults,
        IEnumerable<GitPullRequest> prs,
        CancellationToken cancellationToken) =>
        defaults is null ? new Dictionary<Guid, string>() : await defaults.ForAsync(prs, cancellationToken);

    private static string? DefaultBranchOf(IReadOnlyDictionary<Guid, string> branches, GitPullRequest pr) =>
        pr.Repository is { } repository && branches.TryGetValue(repository.Id, out var branch) ? branch : null;

    private static async Task<PullRequestList> WithDetailsAsync(
        ActiveConnection connection,
        Guid me,
        List<(GitPullRequest Pr, PullRequestGroup Group)> rows,
        IReadOnlyDictionary<Guid, string> branches,
        bool notificationOnly,
        CancellationToken cancellationToken,
        PullRequestDetailReads? kept = null)
    {
        var hasQueue = connection.Profile.MergeQueue?.StatusContext is { Length: > 0 };
        var ordered = rows
            .DistinctBy(r => r.Pr.PullRequestId)
            .OrderByDescending(r => r.Pr.CreationDate ?? DateTimeOffset.MinValue)
            .ThenByDescending(r => r.Pr.PullRequestId)
            .ToList();
        var detailed = ordered
            .Where(r => r.Group != PullRequestGroup.Other && r.Pr.Repository is not null)
            .Where(r => !notificationOnly || r.Group == PullRequestGroup.CreatedByMe)
            .Take(MaxDetailedRows)
            .Select(r => r.Pr.PullRequestId)
            .ToHashSet();
        using var gate = new RequestGate(RequestGate.PerRefresh);

        var snapshots = await Task.WhenAll(ordered.Select(async row =>
        {
            if (!detailed.Contains(row.Pr.PullRequestId))
            {
                return Map(row.Pr, row.Group, me, null, connection.Profile.MergeQueue, DefaultBranchOf(branches, row.Pr));
            }

            var pr = row.Pr;
            var repository = pr.Repository!.Id;
            var known = notificationOnly ? null : kept?.Find(pr);
            var parts = known?.Moving ?? PullRequestReadParts.All;
            var started = kept?.Start();
            var threads = !parts.HasFlag(PullRequestReadParts.Threads) ? Task.FromResult(known!.Reads.Threads!)
                : gate.RunAsync(ct => connection.Git.ListThreadsAsync(connection.Project, repository, pr.PullRequestId, ct), cancellationToken);
            if (notificationOnly)
            {
                return Map(pr, row.Group, me, new(await threads, null, null));
            }

            var statuses = !parts.HasFlag(PullRequestReadParts.Statuses) ? Task.FromResult(known!.Reads.Statuses!)
                : gate.RunAsync(ct => PostedStatuses.ReadAsync(connection, repository, pr.PullRequestId, ct), cancellationToken);
            var evaluations = !parts.HasFlag(PullRequestReadParts.Evaluations) ? Task.FromResult(known!.Reads.Evaluations!)
                : gate.RunAsync(ct => connection.Git.ListPolicyEvaluationsAsync(connection.Project, connection.ProjectId, pr.PullRequestId, ct), cancellationToken);
            await Task.WhenAll(threads, statuses, evaluations);
            var reads = new Reads(await threads, await statuses, await evaluations);
            var snapshot = Map(pr, row.Group, me, reads, connection.Profile.MergeQueue, DefaultBranchOf(branches, pr));
            if (started is { } start)
            {
                kept!.Keep(pr, reads, snapshot, hasQueue, start.Mark, known?.ReadAt ?? start.At);
            }

            return known is null
                ? snapshot with { ListedThreads = new(() => PullRequestRules.Threads(reads.Threads!)) }
                : snapshot with
                {
                    DetailsReadAt = known.ReadAt,
                    ChecksReadAt = parts.HasFlag(PullRequestReadParts.Statuses | PullRequestReadParts.Evaluations) ? null : known.ReadAt,
                };
        }));

        return new PullRequestList(snapshots);
    }
}

/// <summary>One pull request read by id (<see cref="LoadPullRequests.ReadByIdAsync"/>).</summary>
/// <param name="PullRequest">The pull request, with its labels when they were read.</param>
/// <param name="Reads">Its threads, statuses and evaluations.</param>
/// <param name="Me">The signed-in user.</param>
/// <param name="Queue">The profile's merge queue.</param>
/// <param name="Read">The number of the read, taken before it began (<see cref="ReadMarks.Take"/>).</param>
internal sealed record PullRequestById(GitPullRequest PullRequest, LoadPullRequests.Reads Reads, Guid Me, MergeQueueSettings? Queue, long Read)
{
    /// <summary>The pull request as its own tab shows it.</summary>
    public PullRequestDetails Details { get; } = new(
        LoadPullRequests.Map(PullRequest, PullRequestGroup.Other, Me, Reads, Queue) with { CompletionReadById = true },
        PullRequestRules.Threads(Reads.Threads!),
        Read);

    /// <summary>The group of my lists it belongs in; null when it is closed, or neither mine nor mine to review by name.</summary>
    public PullRequestGroup? Group => Details.Snapshot.State switch
    {
        PullRequestState.Active => Details.Snapshot.CreatedByMe ? PullRequestGroup.CreatedByMe
            : Details.Snapshot.MyReviewerEntry is not null ? ReviewGroup
            : null,
        PullRequestState.Completed or PullRequestState.Abandoned => null,
    };

    /// <summary>The group it is in when it is mine to review, by name or through a team; null when it is closed.</summary>
    public PullRequestGroup? ReviewGroup => Details.Snapshot.State != PullRequestState.Active ? null
        : PullRequestRules.ReviewGroup(PullRequest.IsDraft, PullRequest.Reviewers ?? [], Me);

    /// <summary>
    /// Its row in <paramref name="group"/>, with its details only where the list reads them. What an answer by id leaves out is
    /// taken from the row the list holds (<paramref name="held"/>); <paramref name="tags"/> are those known when it carries none.
    /// </summary>
    public PullRequestSnapshot RowIn(PullRequestGroup group, PullRequestSnapshot? held, IReadOnlyList<string>? tags)
    {
        var detailed = group is PullRequestGroup.CreatedByMe or PullRequestGroup.NeedsMyReview;
        var row = LoadPullRequests.Map(PullRequest, group, Me, detailed ? Reads : null, Queue, held?.RepositoryDefaultBranch);
        return row with
        {
            Tags = row.Tags ?? tags ?? held?.Tags,
            CompletionReadById = true,
            ListedThreads = detailed ? new(() => Details.Threads) : null,
        };
    }
}

/// <summary>What <see cref="LoadPullRequests.DetailsAsync"/> reads for one selected row.</summary>
/// <param name="Snapshot">The row with its checks, comments count and policies.</param>
/// <param name="Threads">Its threads as the detail pane shows them.</param>
/// <param name="Read">The number of the read, taken before it began (<see cref="ReadMarks.Take"/>).</param>
public sealed record PullRequestDetails(PullRequestSnapshot Snapshot, IReadOnlyList<PullRequestThread> Threads, long Read);
