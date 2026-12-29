using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The rules that turn Azure DevOps's pull request data into what a row shows. Plain functions over the DTOs the
/// query reads, so tests feed them invented data. Where each rule comes from is in <c>docs/agents/pull-requests.md</c>.
/// </summary>
public static class PullRequestRules
{
    /// <summary>
    /// Why nothing can be written to <paramref name="pr"/>: it is completed or abandoned (read by id, or a row of the
    /// "Abandoned" group). Votes, likes, flags, re-queued checks, auto-complete, publishing, marking as a draft, comments and thread changes are all off then,
    /// as Azure DevOps keeps a closed pull request's review as it was; null while it is active.
    /// </summary>
    public static ActionAvailability? Closed(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.State switch
        {
            PullRequestState.Completed => ActionAvailability.Unavailable($"!{pr.Id} is completed; nothing more can be sent to it."),
            PullRequestState.Abandoned => ActionAvailability.Unavailable(AbandonedReason),
            PullRequestState.Active => null,
        };
    }

    /// <summary>Whether auto-complete is set on <paramref name="pr"/> and can act: it is active, no draft, and names who set it.</summary>
    internal static bool IsAutoCompleting(PullRequestSnapshot pr) =>
        pr is
        {
            IsConfirmedActive: true,
            IsDraft: false,
            AutoCompleteSetById: { } identity,
        }
        && Guid.TryParse(identity, out var setBy) && setBy != Guid.Empty;

    /// <summary>Whether auto-complete on <paramref name="pr"/> waits for the optional policy <paramref name="configurationId"/>.</summary>
    internal static bool IsWaitingFor(PullRequestSnapshot pr, int? configurationId) =>
        configurationId is > 0 and { } id && IsAutoCompleting(pr)
        && pr.Completion is
        {
            AutoCompleteIgnoreConfigIds: { } ignored,
            HasPolicyBypass: false,
            MergeStrategy: not PullRequestMergeStrategy.Unknown,
        }
        && !ignored.Contains(id);

    /// <summary>Why every write action is off on an abandoned pull request (reactivating it, <see cref="ReactivatePullRequest"/>, is the one write it takes).</summary>
    public const string AbandonedReason = "This pull request is abandoned.";

    /// <summary>The votes Azure DevOps uses.</summary>
    public const int Approved = 10;
    public const int ApprovedWithSuggestions = 5;
    public const int NoVote = 0;
    public const int WaitingForAuthor = -5;
    public const int Rejected = -10;

    /// <summary>Somebody asks the author for changes, and nobody has rejected it: the votes alone say it.</summary>
    public static bool WaitsForAuthor(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.ReviewState == ReviewState.ChangesRequested && !pr.Reviewers.Any(r => !r.HasDeclined && r.Vote <= Rejected);
    }

    // Reviews, comments and merge strategy have their own presentation. Their evaluations enter the Checks section
    // only when the user can act on the PR's auto-complete preference.
    private static readonly HashSet<Guid> _policiesShownElsewhere =
    [
        PolicyTypes.MinimumReviewers,
        PolicyTypes.RequiredReviewers,
        PolicyTypes.CommentRequirements,
        PolicyTypes.MergeStrategy,
    ];

    /// <summary>
    /// Where the reviews stand: changes requested when anyone rejected or waits for the author; else waiting while a
    /// required reviewer has not voted or a <b>blocking</b> reviewer policy has not passed (a non-blocking one, such as
    /// optional reviewers added automatically, never makes it wait); else approved when anyone approved (the author too:
    /// whether the author's vote counts is the minimum-reviewer policy's to say, and its evaluation says it) or a blocking
    /// reviewer policy passed; else waiting. Declined reviewers do not count. Without evaluations (a row whose details
    /// were not read) only the votes decide.
    /// </summary>
    public static ReviewState Review(IReadOnlyList<IdentityRefWithVote> reviewers, IReadOnlyList<PolicyEvaluationRecord>? evaluations) =>
        ReviewWait(reviewers, evaluations).State;

    /// <summary>
    /// <see cref="Review"/> with what a waiting state waits for, in words ("At least 2 approvals (the author's own does
    /// not count)", "Noor Sample (required reviewer)", "an approval"); null when it does not wait.
    /// </summary>
    public static (ReviewState State, string? WaitingFor) ReviewWait(IReadOnlyList<IdentityRefWithVote> reviewers, IReadOnlyList<PolicyEvaluationRecord>? evaluations)
    {
        ArgumentNullException.ThrowIfNull(reviewers);
        var counted = reviewers.Where(r => !r.HasDeclined).ToList();
        if (counted.Any(r => r.Vote < NoVote))
        {
            return (ReviewState.ChangesRequested, null);
        }

        var waiting = new List<string>();
        waiting.AddRange(counted.Where(r => r.IsRequired && r.Vote == NoVote)
            .Select(r => $"{r.DisplayName ?? r.UniqueName ?? "someone"} (required reviewer)"));
        var applying = ReviewerEvaluations(evaluations).ToList();
        var names = ReviewerPolicyNames(applying, reviewers);
        var blocking = applying.Where(e => e.Configuration!.IsBlocking == true).ToList();
        waiting.AddRange(blocking.Where(e => e.Status != PolicyEvaluationStatus.Approved).Select(e => LowerFirst(names[e])));

        // What it waits for is said only once the policies are read: before that a row's state rests on the votes alone,
        // and "an approval" could turn into "approved" (or into another wait) when the policies arrive.
        var known = evaluations is not null;
        if (waiting.Count > 0)
        {
            return (ReviewState.Waiting, known ? WordText.Join(waiting) : null);
        }

        return counted.Any(r => r.Vote > NoVote) || blocking.Count > 0
            ? (ReviewState.Approved, null)
            : (ReviewState.Waiting, known ? "an approval" : null);
    }

    // A policy's name inside a sentence: "at least 2 approvals" (a person's name is never passed here).
    private static string LowerFirst(string text) =>
        text.Length > 0 && char.IsUpper(text[0]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    /// <summary>
    /// The reviewer policies that apply, as lines beside the reviewers: each one's name in words, its state (passed, or
    /// waiting; never failed: a rejection already shows as changes requested) and whether it blocks completion.
    /// </summary>
    public static IReadOnlyList<CheckSnapshot> ReviewerPolicies(IReadOnlyList<PolicyEvaluationRecord> evaluations, IReadOnlyList<IdentityRefWithVote> reviewers)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        ArgumentNullException.ThrowIfNull(reviewers);
        var applying = ReviewerEvaluations(evaluations).ToList();
        var names = ReviewerPolicyNames(applying, reviewers);
        return [.. applying.Select(e => new CheckSnapshot(
            names[e],
            e.Status == PolicyEvaluationStatus.Approved ? CheckState.Succeeded : CheckState.Waiting,
            e.Configuration!.IsBlocking == true ? "required" : "optional",
            e.Configuration.IsBlocking == true))];
    }

    /// <summary>
    /// The reviewer policies' names, told apart: each one's <see cref="ReviewerPolicyName"/>, and when two still read the
    /// same (two policies adding the same reviewers on other paths), a number after each: "(1 of 2)".
    /// </summary>
    public static IReadOnlyDictionary<PolicyEvaluationRecord, string> ReviewerPolicyNames(
        IReadOnlyList<PolicyEvaluationRecord> evaluations, IReadOnlyList<IdentityRefWithVote> reviewers)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        // By reference: two evaluations can be equal as records.
        var names = new Dictionary<PolicyEvaluationRecord, string>(ReferenceEqualityComparer.Instance);
        foreach (var evaluation in evaluations)
        {
            names[evaluation] = ReviewerPolicyName(evaluation, reviewers);
        }

        foreach (var same in evaluations.GroupBy(e => names[e], StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            var count = same.Count();
            var n = 0;
            foreach (var evaluation in same)
            {
                names[evaluation] = $"{names[evaluation]} ({(++n).ToString(CultureInfo.InvariantCulture)} of {count.ToString(CultureInfo.InvariantCulture)})";
            }
        }

        return names;
    }

    /// <summary>
    /// A reviewer policy in words: "At least 2 approvals" (with whose does not count, when it says so), or
    /// "Required reviewers added automatically" / "Optional reviewers added automatically" (the automatically included
    /// reviewers policy, by whether it blocks) with the reviewers it adds that are on the pull request ("…: Noor Sample,
    /// Orders team"; their count when none of them is) and the paths it applies to ("for /src/Export/*").
    /// </summary>
    public static string ReviewerPolicyName(PolicyEvaluationRecord evaluation, IReadOnlyList<IdentityRefWithVote>? reviewers = null)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        var configuration = evaluation.Configuration!;
        if (configuration.Type?.Id == PolicyTypes.MinimumReviewers)
        {
            var count = configuration.Settings?.MinimumApproverCount is > 0 and var n ? n : 1;
            var name = count == 1 ? "At least 1 approval" : $"At least {count.ToString(CultureInfo.InvariantCulture)} approvals";
            return name + WhoDoesNotCount(configuration.Settings);
        }

        var kind = configuration.IsBlocking == true ? "Required reviewers added automatically" : "Optional reviewers added automatically";
        var ids = (configuration.Settings?.RequiredReviewerIds ?? [])
            .Select(text => Guid.TryParse(text, out var id) ? id : (Guid?)null)
            .OfType<Guid>()
            .ToList();
        var named = ids
            .Select(id => (reviewers ?? []).FirstOrDefault(r => r.Id is { } reviewer && Guid.TryParse(reviewer, out var g) && g == id))
            .Where(r => r is not null)
            .Select(r => r!.DisplayName ?? r.UniqueName)
            .OfType<string>()
            .ToList();
        var who = named.Count > 0 ? $": {string.Join(", ", named)}"
            : ids.Count == 1 ? " (1 reviewer)"
            : ids.Count > 1 ? $" ({ids.Count.ToString(CultureInfo.InvariantCulture)} reviewers)"
            : string.Empty;
        var paths = configuration.Settings?.FilenamePatterns is { Count: > 0 } patterns ? $" for {string.Join(", ", patterns)}" : string.Empty;
        return kind + paths + who + WhoDoesNotCount(configuration.Settings);
    }

    /// <summary>What one policy that is not met is called where it is said what a merge waits for; null when it has no name to say.</summary>
    internal static string? OpenPolicyName(PolicyEvaluationRecord evaluation, IReadOnlyList<IdentityRefWithVote> reviewers) => evaluation.Configuration switch
    {
        { Type.Id: var type } when type == PolicyTypes.MinimumReviewers || type == PolicyTypes.RequiredReviewers => ReviewerPolicyName(evaluation, reviewers),
        { Type.Id: var type } when type == PolicyTypes.CommentRequirements => "The comments to be resolved",

        // Which way it is merged is asked before.
        { Type.Id: var type } when type == PolicyTypes.MergeStrategy => null,
        { } => Checks([evaluation], [], null) is [{ Name: var name }] ? name : null,
        null => null,
    };

    // Whose approval a reviewer policy does not count, as far as it says so.
    private static string? WhoDoesNotCount(PolicySettings? settings) => settings switch
    {
        { CreatorVoteCounts: false, BlockLastPusherVote: true } => " (the author's own and the last pusher's do not count)",
        { CreatorVoteCounts: false } => " (the author's own does not count)",
        { BlockLastPusherVote: true } => " (the last pusher's does not count)",
        _ => null,
    };

    // The enabled, applicable minimum-reviewer and automatically-included-reviewer evaluations.
    internal static IEnumerable<PolicyEvaluationRecord> ReviewerEvaluations(IReadOnlyList<PolicyEvaluationRecord>? evaluations) =>
        (evaluations ?? []).Where(e => e.Configuration is { IsInForce: true, Type: { } type }
            && (type.Id == PolicyTypes.MinimumReviewers || type.Id == PolicyTypes.RequiredReviewers)
            && e.Status != PolicyEvaluationStatus.NotApplicable);

    /// <summary>
    /// Enabled, applicable policy evaluations and the latest post of each uncovered status context.
    /// With <paramref name="includeAutoCompleteOnlyChecks"/>, policies shown elsewhere are kept as candidates for the
    /// auto-complete action.
    /// </summary>
    public static IReadOnlyList<CheckSnapshot> Checks(
        IReadOnlyList<PolicyEvaluationRecord> evaluations,
        IReadOnlyList<GitPullRequestStatus> statuses,
        string? mergeQueueContext,
        IReadOnlyList<IdentityRefWithVote>? reviewers = null,
        bool includeAutoCompleteOnlyChecks = false)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        ArgumentNullException.ThrowIfNull(statuses);
        var checks = new List<CheckSnapshot>();
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyDictionary<PolicyEvaluationRecord, string>? reviewerNames = null;

        // Each status context's latest post: what a status policy's check links to.
        var latestByContext = statuses
            .Where(s => s.Context is { Name.Length: > 0 })
            .GroupBy(s => ContextKey(s.Context!.Genre, s.Context.Name), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MaxBy(s => s.Id)!, StringComparer.OrdinalIgnoreCase);
        foreach (var evaluation in evaluations)
        {
            if (evaluation.Configuration is not { IsInForce: true } configuration
                || evaluation.Status == PolicyEvaluationStatus.NotApplicable)
            {
                continue;
            }

            string? statusContext = null;
            var shownElsewhere = configuration.Type is { } type && _policiesShownElsewhere.Contains(type.Id);
            if (configuration.Type?.Id == PolicyTypes.Status && configuration.Settings?.StatusName is { Length: > 0 } statusName)
            {
                statusContext = ContextKey(configuration.Settings.StatusGenre, statusName);
                covered.Add(statusContext);

                shownElsewhere = MergeQueueStatus.IsQueueContext(new GitStatusContext(configuration.Settings.StatusGenre, statusName), mergeQueueContext);
            }

            var optionalId = configuration is { Id: > 0, IsBlocking: false }
                && evaluation.Status is PolicyEvaluationStatus.Queued or PolicyEvaluationStatus.Running
                    or PolicyEvaluationStatus.Rejected or PolicyEvaluationStatus.Broken
                ? configuration.Id : (int?)null;
            if (shownElsewhere && (!includeAutoCompleteOnlyChecks || optionalId is null))
            {
                continue;
            }

            var name = FirstText(configuration.Settings?.DisplayName, configuration.Settings?.DefaultDisplayName,
                statusContext, configuration.Type?.DisplayName) ?? "Policy";
            if (configuration.Type?.Id is { } typeId && (typeId == PolicyTypes.MinimumReviewers || typeId == PolicyTypes.RequiredReviewers))
            {
                reviewerNames ??= ReviewerPolicyNames([.. ReviewerEvaluations(evaluations)], reviewers ?? []);
                name = reviewerNames[evaluation];
            }
            var check = new CheckSnapshot(name, FromPolicy(evaluation.Status), configuration.IsBlocking == true ? "required" : "optional", configuration.IsBlocking == true)
            {
                OptionalPolicyConfigurationId = optionalId,
                OnlyWhenAutoCompleteWaits = shownElsewhere,
                EvaluationId = evaluation.EvaluationId == Guid.Empty ? null : evaluation.EvaluationId,
            };
            if (configuration.Type?.Id == PolicyTypes.Build)
            {
                check = check with
                {
                    RunId = RunOf(evaluation),
                    PipelineId = evaluation.BuildContext?.BuildDefinitionId ?? configuration.Settings?.BuildDefinitionId,
                    NoRunReason = NoRunReason(evaluation),
                    RunIsNotCurrent = RunIsNotCurrent(evaluation),
                    IsBuild = true,
                    IsExpired = evaluation.BuildContext?.IsExpired == true,
                    FinishedAt = evaluation.CompletedDate,
                };
            }
            else if (statusContext is not null)
            {
                check = check with
                {
                    IsStatus = true,
                    TargetUrl = latestByContext.TryGetValue(statusContext, out var posted) ? FirstText(posted.TargetUrl) : null,
                };
            }

            checks.Add(check);
        }

        var latest = statuses
            .Where(s => s.Context is { Name.Length: > 0 } && !MergeQueueStatus.IsQueueContext(s.Context, mergeQueueContext))
            .GroupBy(s => ContextKey(s.Context!.Genre, s.Context.Name), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(s => s.Id)!)
            .Where(s => !covered.Contains(ContextKey(s.Context!.Genre, s.Context.Name)))
            .OrderBy(s => s.Id);
        foreach (var status in latest)
        {
            var state = FromStatus(status.State);
            if (state is { } known)
            {
                // A status no status policy covers blocks nothing: it is optional.
                var description = FirstText(status.Description);
                checks.Add(new CheckSnapshot(
                    ContextKey(status.Context!.Genre, status.Context.Name), known, description is null ? "optional" : $"optional · {description}", IsBlocking: false,
                    TargetUrl: FirstText(status.TargetUrl), IsStatus: true));
            }
        }

        return checks;
    }

    /// <summary>
    /// A build policy's run: its evaluation context's build id (assumed name <c>buildId</c>), unless the context says the
    /// build expired (<c>isExpired</c>, assumed): an expired run no longer counts, so the check has none to open.
    /// </summary>
    public static int? RunOf(PolicyEvaluationRecord evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        return evaluation.BuildContext is { BuildId: > 0 and var id, IsExpired: not true } ? id : null;
    }

    /// <summary>
    /// A build policy's run built older source than the pull request has now (<c>buildIsNotCurrent</c>, assumed): the run
    /// it links to is an older one, which the check's tooltip says.
    /// </summary>
    public static bool RunIsNotCurrent(PolicyEvaluationRecord evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        return RunOf(evaluation) is not null && evaluation.BuildContext?.BuildIsNotCurrent == true;
    }

    /// <summary>
    /// Why a build policy has no run to open (the check's tooltip): its build expired; none was queued yet (only said of a
    /// queued policy, Azure DevOps's state before its build runs); else the run is not known (the context names none).
    /// </summary>
    public static string? NoRunReason(PolicyEvaluationRecord evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        return RunOf(evaluation) is not null
            ? null
            : evaluation.BuildContext?.IsExpired == true
                ? "Its build expired (the branch changed since it ran), so no run counts: queue it again on the pull request's page."
                : evaluation.Status == PolicyEvaluationStatus.Queued
                    ? "No run yet: its build has not been queued for this pull request."
                    : "The run is not known: Azure DevOps did not say which run this check is.";
    }

    /// <summary>All checks together, worst first: failed, running, waiting, succeeded; none when there are none.</summary>
    public static CheckState Summarize(IEnumerable<CheckState> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        return checks.DefaultIfEmpty(CheckState.None).Max();
    }

    /// <summary>
    /// The pull request's checks summary: the worst state of the blocking checks only, since optional ones do not block
    /// completion. With no blocking check it comes from the optional ones, but a failure there is a warning (waiting),
    /// never failed. Optional failures still show: <see cref="OptionalFailed"/>.
    /// </summary>
    public static CheckState ChecksSummary(IReadOnlyList<CheckSnapshot> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        if (checks.Any(c => c.IsBlocking))
        {
            return Summarize(checks.Where(c => c.IsBlocking).Select(c => c.State));
        }

        var optional = Summarize(checks.Where(c => !c.OnlyWhenAutoCompleteWaits).Select(c => c.State));
        return optional == CheckState.Failed ? CheckState.Waiting : optional;
    }

    /// <summary>The optional checks that failed (they do not make the summary failed).</summary>
    public static IReadOnlyList<CheckSnapshot> OptionalFailed(IReadOnlyList<CheckSnapshot> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        return [.. checks.Where(c => !c.OnlyWhenAutoCompleteWaits && !c.IsBlocking && c.State == CheckState.Failed)];
    }

    /// <summary>
    /// Threads that still need an answer: active or pending, not deleted, and written by a person (not Azure
    /// DevOps's own notes on votes, pushes and auto-complete, which carry <c>CodeReviewThreadType</c> or a
    /// system comment).
    /// </summary>
    public static int UnresolvedComments(IReadOnlyList<GitPullRequestCommentThread> threads)
    {
        ArgumentNullException.ThrowIfNull(threads);
        return threads.Count(t => IsShown(t) && t.Status is CommentThreadStatus.Active or CommentThreadStatus.Pending);
    }

    /// <summary>
    /// The labels (tags) shown: the active ones by name, in Azure DevOps's order, each once (case ignored); an inactive or
    /// unnamed label is left out.
    /// </summary>
    public static IReadOnlyList<string> Tags(IReadOnlyList<WebApiTagDefinition> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        return [.. labels
            .Where(l => l.Active && !string.IsNullOrWhiteSpace(l.Name))
            .Select(l => l.Name!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Whether the detail pane shows a thread: not deleted, not written by Azure DevOps itself (<see cref="IsSystem"/>),
    /// and with a comment left that is neither deleted nor a system note. The row's comment count
    /// (<see cref="UnresolvedComments"/>) counts the unresolved ones of these, so the two always agree.
    /// </summary>
    public static bool IsShown(GitPullRequestCommentThread thread)
    {
        ArgumentNullException.ThrowIfNull(thread);
        return !thread.IsDeleted && !IsSystem(thread) && (thread.Comments ?? []).Any(IsShown);
    }

    /// <summary>
    /// The comments shown (the pane's rule) that someone other than <paramref name="me"/> wrote, in thread and comment
    /// order: what the "comment on my pull request" notification compares. A comment without an author id counts as
    /// someone else's.
    /// </summary>
    public static IReadOnlyList<CommentMark> OthersComments(IReadOnlyList<GitPullRequestCommentThread> threads, Guid me)
    {
        ArgumentNullException.ThrowIfNull(threads);
        return [.. threads
            .Where(IsShown)
            .OrderBy(t => t.Id)
            .SelectMany(t => (t.Comments ?? [])
                .Where(c => IsShown(c) && !PersonKey.IsSame(c.Author?.Id, me))
                .OrderBy(c => c.Id)
                .Select(c => new CommentMark(t.Id, c.Id, c.PublishedDate, c.Author?.DisplayName ?? c.Author?.UniqueName ?? "someone")))];
    }

    /// <summary>The threads the detail pane shows (<see cref="IsShown(GitPullRequestCommentThread)"/>), each with its shown comments in order.</summary>
    public static IReadOnlyList<PullRequestThread> Threads(IReadOnlyList<GitPullRequestCommentThread> threads)
    {
        ArgumentNullException.ThrowIfNull(threads);
        return new PullRequestThreads([.. threads.Where(IsShown).Select(t => new PullRequestThread(
            t.Id,
            StatusOf(t.Status),
            string.IsNullOrWhiteSpace(t.ThreadContext?.FilePath) ? null : t.ThreadContext!.FilePath,
            t.ThreadContext?.RightFileStart?.Line ?? t.ThreadContext?.LeftFileStart?.Line,
            [.. (t.Comments ?? []).Where(IsShown).OrderBy(c => c.Id).Select(c => new ThreadComment(
                c.Id,
                c.Author?.DisplayName ?? c.Author?.UniqueName ?? "someone",
                c.Content ?? string.Empty,
                c.PublishedDate,
                c.Author?.Id,
                c.Author?.Descriptor)
            {
                Likes = Likers(c.UsersLiked),
            })])
        {
            Identities = [.. (t.Identities?.Values ?? [])
                .Where(i => i is not null && !string.IsNullOrWhiteSpace(i.Id) && !string.IsNullOrWhiteSpace(i.DisplayName))
                .Select(i => new PersonKey(i.Id, i.DisplayName!, i.IsContainer == true, i.Descriptor))],
            Anchor = AnchorOf(t),
            Tracking = TrackingOf(t),
            LastUpdated = t.LastUpdatedDate,
            Published = t.PublishedDate,
        })], Votes(threads));
    }

    /// <summary>
    /// The votes people cast, from Azure DevOps's <c>VoteUpdate</c> system threads: who (<c>CodeReviewVotedByTfId</c>,
    /// else the note's author), when the thread was published, and the vote. A reset (0) is left out, as is one without
    /// a voter or a time.
    /// </summary>
    public static IReadOnlyList<ReviewVote> Votes(IReadOnlyList<GitPullRequestCommentThread> threads)
    {
        ArgumentNullException.ThrowIfNull(threads);
        var votes = new List<ReviewVote>();
        foreach (var t in threads)
        {
            if (t.IsDeleted || t.Properties is not { } properties || !string.Equals(properties.CodeReviewThreadType?.Value, "VoteUpdate", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var voter = properties.CodeReviewVotedByTfId?.Text ?? (t.Comments is [{ } note, ..] ? note.Author?.Id : null);
            var at = t.PublishedDate ?? (t.Comments is [{ } first, ..] ? first.PublishedDate : null);
            if (!string.IsNullOrWhiteSpace(voter) && at is { } time && properties.CodeReviewVoteResult?.Text != "0")
            {
                votes.Add(new ReviewVote(voter, time));
            }
        }

        return votes;
    }

    /// <summary>Whether <paramref name="me"/> (the signed-in user's id) is among <paramref name="likes"/>; false while not known.</summary>
    public static bool IsLikedBy(IReadOnlyList<PersonKey> likes, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(likes);
        return me is { } id && likes.Any(p => PersonKey.IsSame(p.Id, id));
    }

    /// <summary>
    /// A comment's likers from <c>usersLiked</c>: once each (by id; one without an id is kept as it is), named by their
    /// display name only, never the sign-in name; a missing or blank name reads "someone". Missing or null means none.
    /// </summary>
    public static IReadOnlyList<PersonKey> Likers(IReadOnlyList<IdentityRef?>? usersLiked)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. (usersLiked ?? []).OfType<IdentityRef>()
            .Where(p => string.IsNullOrWhiteSpace(p.Id) || seen.Add(p.Id.Trim()))
            .Select(p => new PersonKey(p.Id, string.IsNullOrWhiteSpace(p.DisplayName) ? "someone" : p.DisplayName, p.IsContainer == true, p.Descriptor))];
    }

    /// <summary>
    /// The likes' tooltip: <c>Liked by you, Noor Sample and Ivo Sample</c> (you first, then in Azure DevOps's order, by
    /// name only); null without likes.
    /// </summary>
    public static string? LikesText(IReadOnlyList<PersonKey> likes, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(likes);
        if (likes.Count == 0)
        {
            return null;
        }

        var mine = IsLikedBy(likes, me);
        var names = likes
            .Where(p => !(mine && PersonKey.IsSame(p.Id, me!.Value)))
            .Select(p => p.Name)
            .ToList();
        if (mine)
        {
            names.Insert(0, "you");
        }

        return $"Liked by {WordText.Join(names)}";
    }

    /// <summary>
    /// Threads in the Comments tab's order (<paramref name="thread"/> gives each item's thread): by
    /// <see cref="PullRequestThread.LastActivity"/>, newest or oldest first; equal times by thread id, the later thread
    /// (the higher id) counting as the newer; a thread without any date counts as the oldest.
    /// </summary>
    public static IReadOnlyList<T> InOrder<T>(IEnumerable<T> items, ThreadOrder order, Func<T, PullRequestThread> thread)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(thread);
        var oldestFirst = items
            .OrderBy(i => thread(i).LastActivity ?? DateTimeOffset.MinValue)
            .ThenBy(i => thread(i).Id)
            .ToList();
        if (order == ThreadOrder.NewestFirst)
        {
            oldestFirst.Reverse();
        }

        return oldestFirst;
    }

    // The thread's lines as threadContext gives them (the tracked place when it was tracked), with the iterations it was
    // written on; null on the pull request itself or on a file without a line.
    private static DiffThreadAnchor? AnchorOf(GitPullRequestCommentThread t)
    {
        var context = t.ThreadContext;
        if (context is null || string.IsNullOrWhiteSpace(context.FilePath))
        {
            return null;
        }

        static (int, int)? Of(CommentPosition? p) => p is { Line: > 0 } ? (p.Line, Math.Max(1, p.Offset)) : null;
        var anchor = DiffThreadAnchor.FromContext(context.FilePath, Of(context.RightFileStart), Of(context.RightFileEnd), Of(context.LeftFileStart), Of(context.LeftFileEnd));
        var pr = t.PullRequestThreadContext;
        return anchor is null ? null : anchor with
        {
            ChangeTrackingId = pr?.ChangeTrackingId ?? 0,
            FirstIteration = pr?.IterationContext?.FirstComparingIteration ?? 0,
            SecondIteration = pr?.IterationContext?.SecondComparingIteration ?? 0,
        };
    }

    private static ThreadTracking? TrackingOf(GitPullRequestCommentThread t)
    {
        if (t.PullRequestThreadContext?.TrackingCriteria is not { } criteria || (criteria.FirstComparingIteration <= 0 && criteria.SecondComparingIteration <= 0))
        {
            return null;
        }

        var original = criteria.OrigRightFileStart ?? criteria.OrigLeftFileStart;
        return new ThreadTracking(
            Math.Max(0, criteria.FirstComparingIteration),
            Math.Max(0, criteria.SecondComparingIteration),
            original is { Line: > 0 } ? original.Line : null,
            string.IsNullOrWhiteSpace(criteria.OrigFilePath) ? null : criteria.OrigFilePath);
    }

    /// <summary>A thread status in words: <c>Active</c>, <c>Resolved</c> (fixed), <c>Won't fix</c>, ….</summary>
    public static string DescribeStatus(ThreadStatus status) => status switch
    {
        ThreadStatus.Active => "Active",
        ThreadStatus.Pending => "Pending",
        ThreadStatus.Fixed => "Resolved",
        ThreadStatus.WontFix => "Won't fix",
        ThreadStatus.Closed => "Closed",
        ThreadStatus.ByDesign => "By design",
        ThreadStatus.Unknown => "No status",
    };

    /// <summary>A thread status's dot: active running, pending waiting, resolved succeeded, the others neutral.</summary>
    public static StatusKind ThreadStatusKind(ThreadStatus status) => status switch
    {
        ThreadStatus.Active => StatusKind.Running,
        ThreadStatus.Pending => StatusKind.Waiting,
        ThreadStatus.Fixed => StatusKind.Succeeded,
        ThreadStatus.WontFix or ThreadStatus.Closed or ThreadStatus.ByDesign or ThreadStatus.Unknown => StatusKind.Neutral,
    };

    private static bool IsShown(GitPullRequestComment comment) => !comment.IsDeleted && comment.CommentType != CommentType.System;

    /// <summary>A thread's status from the one Azure DevOps sent.</summary>
    internal static ThreadStatus StatusOf(CommentThreadStatus status) => status switch
    {
        CommentThreadStatus.Active => ThreadStatus.Active,
        CommentThreadStatus.Pending => ThreadStatus.Pending,
        CommentThreadStatus.Fixed => ThreadStatus.Fixed,
        CommentThreadStatus.WontFix => ThreadStatus.WontFix,
        CommentThreadStatus.Closed => ThreadStatus.Closed,
        CommentThreadStatus.ByDesign => ThreadStatus.ByDesign,
        _ => ThreadStatus.Unknown,
    };

    /// <summary>Whether a thread was written by Azure DevOps itself.</summary>
    public static bool IsSystem(GitPullRequestCommentThread thread)
    {
        ArgumentNullException.ThrowIfNull(thread);
        return !string.IsNullOrEmpty(thread.Properties?.CodeReviewThreadType?.Value)
            || thread.Comments is [{ CommentType: CommentType.System }, ..];
    }

    /// <summary>My vote, or null when I am not a reviewer by name.</summary>
    public static int? MyVote(IReadOnlyList<IdentityRefWithVote> reviewers, Guid me)
    {
        ArgumentNullException.ThrowIfNull(reviewers);
        return reviewers.FirstOrDefault(r => PersonKey.IsSame(r.Id, me)) is { } mine ? mine.Vote : null;
    }

    /// <summary>
    /// The group of a pull request I review: needs my review when it is not a draft and I have not voted (or I
    /// am only in through a group) nor declined; other otherwise.
    /// </summary>
    public static PullRequestGroup ReviewGroup(bool isDraft, IReadOnlyList<IdentityRefWithVote> reviewers, Guid me)
    {
        ArgumentNullException.ThrowIfNull(reviewers);
        var mine = reviewers.FirstOrDefault(r => PersonKey.IsSame(r.Id, me));
        return !isDraft && mine is not { HasDeclined: true } && (mine?.Vote ?? NoVote) == NoVote
            ? PullRequestGroup.NeedsMyReview
            : PullRequestGroup.Other;
    }

    /// <summary>
    /// The row's status dot: neutral for a draft, failed for a conflict or a failed merge queue status (its check is
    /// hidden, so the dot carries it), else the checks summary (blocking checks only).
    /// </summary>
    public static StatusKind RowStatus(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (pr.IsDraft || pr.State == PullRequestState.Abandoned)
        {
            return StatusKind.Neutral;
        }

        return pr.HasConflicts || MergeQueueState.Of(pr) is { Tone: BadgeTone.Failed } ? StatusKind.Failed : ToStatus(pr.ChecksSummary);
    }

    /// <summary>The status colour of a check state.</summary>
    public static StatusKind ToStatus(CheckState state) => state switch
    {
        CheckState.Succeeded => StatusKind.Succeeded,
        CheckState.Failed => StatusKind.Failed,
        CheckState.Running => StatusKind.Running,
        CheckState.Waiting => StatusKind.Waiting,
        CheckState.None => StatusKind.Neutral,
    };

    /// <summary>A vote in words.</summary>
    public static string DescribeVote(int vote) => vote switch
    {
        >= Approved => "Approved",
        >= ApprovedWithSuggestions => "Approved with suggestions",
        <= Rejected => "Rejected",
        <= WaitingForAuthor => "Waiting for author",
        _ => "No vote",
    };

    /// <summary>A branch without <c>refs/heads/</c>.</summary>
    public static string BranchName(string? refName) =>
        GitRefs.Branch(refName) ?? string.Empty;

    /// <summary>A pull request's state from the status Azure DevOps sent; one the client does not know counts as active.</summary>
    internal static PullRequestState StateOf(PullRequestStatus status) => status switch
    {
        PullRequestStatus.Completed => PullRequestState.Completed,
        PullRequestStatus.Abandoned => PullRequestState.Abandoned,
        _ => PullRequestState.Active,
    };

    /// <summary>A pull request's state in a word: <c>Completed</c>, <c>Abandoned</c>, <c>Draft</c> (an active one that is a draft) or <c>Active</c>.</summary>
    internal static string StateText(PullRequestState state, bool isDraft) => state switch
    {
        PullRequestState.Completed => "Completed",
        PullRequestState.Abandoned => "Abandoned",
        PullRequestState.Active => isDraft ? "Draft" : "Active",
    };

    private static CheckState FromPolicy(PolicyEvaluationStatus status) => status switch
    {
        PolicyEvaluationStatus.Approved => CheckState.Succeeded,
        PolicyEvaluationStatus.Rejected or PolicyEvaluationStatus.Broken => CheckState.Failed,
        PolicyEvaluationStatus.Running => CheckState.Running,
        // Azure DevOps's enum: queued, and anything newer, is still waited for.
        _ => CheckState.Waiting,
    };

    private static CheckState? FromStatus(GitStatusState state) => state switch
    {
        GitStatusState.Succeeded or GitStatusState.PartiallySucceeded => CheckState.Succeeded,
        GitStatusState.Failed or GitStatusState.Error => CheckState.Failed,
        GitStatusState.Pending => CheckState.Running,
        // Azure DevOps's enum: a status that says nothing is no check.
        _ => null,
    };

    /// <summary>A status's context as the profile names it: <c>genre/name</c>, or the name alone.</summary>
    internal static string ContextKey(string? genre, string? name) =>
        string.IsNullOrEmpty(genre) ? name ?? string.Empty : $"{genre}/{name}";

    private static string? FirstText(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
