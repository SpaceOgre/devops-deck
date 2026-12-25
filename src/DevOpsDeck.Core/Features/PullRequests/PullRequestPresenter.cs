using System.Globalization;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The icon of a badge's compact form.</summary>
public enum BadgeIcon
{
    None,
    Comment,
    AutoComplete,
}

/// <summary>A label on a row or in the detail pane.</summary>
/// <param name="Text">The full label.</param>
/// <param name="Tone">Its colour.</param>
/// <param name="CompactText">The short label when the row is narrow (empty: icon only); null keeps <paramref name="Text"/>.</param>
/// <param name="Icon">The icon before the compact label.</param>
/// <param name="ToolTip">What hovering says; null repeats <paramref name="Text"/>.</param>
public sealed record PullRequestBadge(string Text, BadgeTone Tone, string? CompactText = null, BadgeIcon Icon = BadgeIcon.None, string? ToolTip = null)
{
    public string Compact => CompactText ?? Text;

    public bool HasCompactText => Compact.Length > 0;

    public bool IsCommentIcon => Icon == BadgeIcon.Comment;

    public bool IsAutoCompleteIcon => Icon == BadgeIcon.AutoComplete;

    public string Tip => ToolTip ?? Text;
}

/// <summary>A check in the detail pane.</summary>
/// <param name="Name">The policy's or status's name.</param>
/// <param name="Status">Its colour.</param>
/// <param name="Metadata">Its state and detail: <c>failed · required</c>.</param>
public sealed record CheckRow(string Name, StatusKind Status, string Metadata)
{
    /// <summary>A build policy's run (<see cref="CheckSnapshot.RunId"/>), or null.</summary>
    public int? RunId { get; init; }

    /// <summary>A status's target URL (<see cref="CheckSnapshot.TargetUrl"/>), or null.</summary>
    public string? TargetUrl { get; init; }

    /// <summary>Why a build policy has no run to open (<see cref="CheckSnapshot.NoRunReason"/>), or null.</summary>
    public string? NoRunReason { get; init; }

    /// <summary>A build check's pipeline (<see cref="CheckSnapshot.PipelineId"/>).</summary>
    public int? PipelineId { get; init; }

    /// <summary>A build policy's run built older source than the pull request has now (<see cref="CheckSnapshot.RunIsNotCurrent"/>).</summary>
    public bool RunIsNotCurrent { get; init; }

    /// <summary>The check failed: opening its run beside opens the run's first failed job, when a job failed.</summary>
    public bool IsFailed => Status == StatusKind.Failed;

    /// <summary>The optional policy's configuration id, when its evaluation is still outstanding.</summary>
    public int? OptionalPolicyConfigurationId { get; init; }

    internal bool OnlyWhenAutoCompleteWaits { get; init; }

    /// <summary>The policy's evaluation id (<see cref="CheckSnapshot.EvaluationId"/>): what Re-queue sends; null for a status.</summary>
    public Guid? EvaluationId { get; init; }

    /// <summary>A build validation policy (<see cref="CheckSnapshot.IsBuild"/>).</summary>
    public bool IsBuild { get; init; }

    /// <summary>A build policy whose build expired (<see cref="CheckSnapshot.IsExpired"/>).</summary>
    public bool IsExpired { get; init; }

    /// <summary>A status check (<see cref="CheckSnapshot.IsStatus"/>).</summary>
    public bool IsStatus { get; init; }

    /// <summary>When a build check's evaluation completed, when sent.</summary>
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>It blocks completion (<see cref="CheckSnapshot.IsBlocking"/>).</summary>
    public bool IsBlocking { get; init; } = true;

    /// <summary>
    /// Re-queue was sent for it and no refresh started since has read it again (<see cref="PullRequestPresenter.Queued"/>):
    /// shown queued, and not offered again.
    /// </summary>
    public bool IsQueuedAgain { get; init; }
}

/// <summary>A reviewer in the detail pane.</summary>
/// <param name="Name">The reviewer, with "(you)" for me.</param>
/// <param name="Status">The vote's colour.</param>
/// <param name="Metadata">The vote and the kind of reviewer: <c>Approved · required</c>.</param>
/// <param name="Person">Who, for their avatar (a group shows the group icon).</param>
/// <param name="FlagTip">The flag's tooltip when the reviewer flagged the pull request (<c>Noor Sample flagged it</c>), else null.</param>
public sealed record ReviewerRow(string Name, StatusKind Status, string Metadata, PersonKey? Person = null, string? FlagTip = null)
{
    /// <summary>Whether the reviewer flagged the pull request: the row shows a flag.</summary>
    public bool IsFlagged => FlagTip is not null;
}

/// <summary>
/// What a pull request looks like in words and labels: the row's badges and metadata, the detail pane's summary,
/// checks and reviewers. Pure functions of the snapshot, so <see cref="PullRequestRowViewModel"/> only
/// holds the results.
/// </summary>
public static class PullRequestPresenter
{
    /// <summary>The branch taken as the default while a repository's own is not known.</summary>
    public const string AssumedDefaultBranch = "main";

    /// <summary>
    /// The target branch for the row's second line (<c>→ release/2026.12</c>), or empty when it is the repository's
    /// default branch (<see cref="PullRequestSnapshot.RepositoryDefaultBranch"/>), else, while that is not known,
    /// <see cref="AssumedDefaultBranch"/>. Branch names compare ignoring case, as Azure DevOps treats them.
    /// </summary>
    public static string TargetNote(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var defaultBranch = string.IsNullOrEmpty(pr.RepositoryDefaultBranch) ? AssumedDefaultBranch : pr.RepositoryDefaultBranch;
        return string.IsNullOrEmpty(pr.TargetBranch) || string.Equals(pr.TargetBranch, defaultBranch, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : "→ " + pr.TargetBranch;
    }

    /// <summary>The author, for their avatar.</summary>
    public static PersonKey Author(PullRequestSnapshot pr) => new(pr.AuthorId, pr.Author, Descriptor: pr.AuthorDescriptor);

    /// <summary>
    /// The reviewer policies that apply, beside the reviewers: "At least 1 approval" with "passed · required",
    /// "Optional reviewers added automatically" with "waiting · optional". None until the details are read.
    /// </summary>
    public static IReadOnlyList<CheckRow> ReviewerPolicies(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return [.. (pr.ReviewerPolicies ?? []).Select(p => new CheckRow(
            p.Name,
            PullRequestRules.ToStatus(p.State),
            $"{(p.State == CheckState.Succeeded ? "passed" : "waiting")} · {p.Detail}"))];
    }

    /// <summary>
    /// What a waiting review state waits for, in words: "Waiting for at least 2 approvals (the author's own does not
    /// count)", "Waiting for Noor Sample (required reviewer) and at least 1 approval"; null when it does not wait or it is
    /// not known (the policies not read yet).
    /// </summary>
    public static string? WaitingForText(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.ReviewState == ReviewState.Waiting && pr.ReviewWaitingFor is { Length: > 0 } what ? $"Waiting for {what}" : null;
    }

    /// <summary>The checks in the detail pane, with their state and detail in words.</summary>
    public static IReadOnlyList<CheckRow> Checks(PullRequestSnapshot pr, bool showAutoCompleteOnlyChecks = true) =>
        [.. pr.Checks.Concat(showAutoCompleteOnlyChecks
            ? pr.AutoCompleteOnlyChecks.Where(c => PullRequestRules.IsWaitingFor(pr, c.OptionalPolicyConfigurationId))
            : []).Select(c => new CheckRow(
            c.Name,
            PullRequestRules.ToStatus(c.State),
            string.IsNullOrEmpty(c.Detail) ? DescribeCheck(c.State) : $"{DescribeCheck(c.State)} · {c.Detail}")
        {
            RunId = c.RunId,
            TargetUrl = c.TargetUrl,
            NoRunReason = c.NoRunReason,
            RunIsNotCurrent = c.RunIsNotCurrent,
            EvaluationId = c.EvaluationId,
            OptionalPolicyConfigurationId = c.OptionalPolicyConfigurationId,
            OnlyWhenAutoCompleteWaits = c.OnlyWhenAutoCompleteWaits,
            IsBuild = c.IsBuild,
            IsExpired = c.IsExpired,
            IsStatus = c.IsStatus,
            IsBlocking = c.IsBlocking,
            FinishedAt = c.FinishedAt,
            PipelineId = c.PipelineId,
        })];

    /// <summary>
    /// The line above the checks, as Azure DevOps's Overview words it: the required checks that failed or wait ("2 of 5
    /// required checks failed · 1 waiting", "All 3 required checks passed"), the optional ones that did not pass ("1
    /// optional check failed"), and the merge state ("No merge conflicts", "Merge conflicts") when the last merge attempt
    /// says (Azure DevOps sends no time for it). Null until the details are read or when there is nothing to say.
    /// </summary>
    public static string? ChecksSummaryLine(IReadOnlyList<CheckRow> checks, bool? mergesCleanly, bool detailsLoaded)
    {
        ArgumentNullException.ThrowIfNull(checks);
        if (!detailsLoaded)
        {
            return null;
        }

        var parts = new List<string>();
        // An expired build counts as expired, whatever its old status: it needs queueing again before it counts.
        var required = checks.Where(c => c.IsBlocking).ToList();
        var expired = required.Count(c => c.IsExpired);
        var failed = required.Count(c => !c.IsExpired && c.Status == StatusKind.Failed);
        var waiting = required.Count(c => !c.IsExpired && c.Status is StatusKind.Running or StatusKind.Waiting);
        var first = true;
        foreach (var (count, what) in (ReadOnlySpan<(int, string)>)[(failed, "failed"), (expired, "expired"), (waiting, "waiting")])
        {
            if (count > 0)
            {
                parts.Add(first ? $"{count} of {required.Count} required {Checks(required.Count)} {what}" : $"{count} {what}");
                first = false;
            }
        }

        if (required.Count > 0 && first)
        {
            parts.Add(required.Count == 1 ? "The required check passed" : $"All {required.Count} required checks passed");
        }

        var optional = checks.Where(c => !c.IsBlocking && !c.OnlyWhenAutoCompleteWaits).ToList();
        var optionalFailed = optional.Count(c => !c.IsExpired && c.Status == StatusKind.Failed);
        var optionalExpired = optional.Count(c => c.IsExpired);
        var optionalWaiting = optional.Count(c => !c.IsExpired && c.Status is StatusKind.Running or StatusKind.Waiting);
        foreach (var (count, what) in (ReadOnlySpan<(int, string)>)[(optionalFailed, "failed"), (optionalExpired, "expired"), (optionalWaiting, "waiting")])
        {
            if (count > 0)
            {
                parts.Add($"{count} optional {Checks(count)} {what}");
            }
        }

        if (optional.Count > 0 && optionalFailed + optionalExpired + optionalWaiting == 0)
        {
            parts.Add(optional.Count == 1 ? "Optional check passed" : "Optional checks passed");
        }

        if (mergesCleanly is { } clean)
        {
            parts.Add(clean ? "No merge conflicts" : "Merge conflicts");
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);

        static string Checks(int count) => count == 1 ? "check" : "checks";
    }

    /// <summary>
    /// A check as it shows once Re-queue was sent, until the next refresh reads it again: queued (waiting), its run and
    /// failure gone.
    /// </summary>
    public static CheckRow Queued(CheckRow check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check with
        {
            Status = StatusKind.Waiting,
            Metadata = $"queued again · {(check.IsBlocking ? "required" : "optional")}",
            RunId = null,
            IsExpired = false,
            IsQueuedAgain = true,
            NoRunReason = "Queued again: the new run is not known until the next refresh.",
        };
    }

    /// <summary>
    /// The reviewers in the detail pane, with their vote and kind (and "declined" when they declined to review it), and a
    /// flag on everyone who flagged it.
    /// </summary>
    public static IReadOnlyList<ReviewerRow> Reviewers(PullRequestSnapshot pr) =>
        [.. pr.Reviewers.Select(r => new ReviewerRow(
            r.IsMe ? $"{r.Name} (you)" : r.Name,
            VoteStatus(r.Vote),
            $"{PullRequestRules.DescribeVote(r.Vote)} · {(r.IsRequired ? "required" : r.IsGroup ? "group" : "optional")}{(r.HasDeclined ? " · declined" : string.Empty)}",
            new PersonKey(r.Id, r.Name, r.IsGroup, r.Descriptor),
            r.IsFlagged ? FlagTip(r) : null))];

    /// <summary>A reviewer's flag in words, its tooltip: <c>You flagged this pull request</c>, <c>Noor Sample flagged this pull request</c>.</summary>
    public static string FlagTip(ReviewerSnapshot reviewer)
    {
        ArgumentNullException.ThrowIfNull(reviewer);
        return $"{(reviewer.IsMe ? "You" : reviewer.Name)} flagged this pull request (Azure DevOps' reviewer flag: marked for attention).";
    }

    /// <summary>The detail pane's badge beside the id: completed, abandoned or a draft; else null (the attention box says the rest).</summary>
    public static PullRequestBadge? StateBadge(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.State switch
        {
            PullRequestState.Completed => new("Completed", BadgeTone.Succeeded),
            PullRequestState.Abandoned => AbandonedBadge(pr),
            PullRequestState.Active => pr.IsDraft ? new("Draft", BadgeTone.Draft) : null,
        };
    }

    /// <summary>
    /// How many approved, for the reviewers' heading (<c>1 approved</c>): people, or groups while only a group's vote is
    /// there, since a member's vote is also the group's. Null when nobody has.
    /// </summary>
    public static string? ApprovedText(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var approved = pr.Reviewers.Where(r => !r.HasDeclined && r.Vote > PullRequestRules.NoVote).ToList();
        var people = approved.Count(r => !r.IsGroup);
        var count = people > 0 ? people : approved.Count;
        return count == 0 ? null : $"{count.ToString(CultureInfo.InvariantCulture)} approved";
    }

    /// <summary>
    /// What stands beside the buttons on my own pull request: its place in the merge queue, else that my own approval does not
    /// count there (a policy says so); null on someone else's and when neither is known.
    /// </summary>
    public static string? OwnNote(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr is not { CreatedByMe: true, State: PullRequestState.Active, IsDraft: false } ? null
            : MergeQueueState.Of(pr)?.Place is { } place ? $"{MergeQueueStatus.Ordinal(place)} in the merge queue"
            : ApprovalCountRules.Of(pr.VotePolicies, pr.CreatedByMe, new Pushes.NotRead()) is ApprovalCount.DoesNotCount { Policy: var policy } ? policy switch
            {
                VotePolicyKind.Minimum => "your own vote does not count here",
                VotePolicyKind.Included => "your own vote does not count for the added reviewers",
            }
            : null;
    }

    /// <summary>The "Abandoned" badge, its tooltip saying when (<c>Abandoned on 12 Dec 2026</c>) when the answer said.</summary>
    public static PullRequestBadge AbandonedBadge(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return new("Abandoned", BadgeTone.Neutral, ToolTip: pr.ClosedAt is { } closed
            ? $"Abandoned on {closed.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}; nothing more can be sent to it."
            : "Abandoned; nothing more can be sent to it.");
    }

    /// <summary>The row's flag tooltip: the signed-in user flagged it.</summary>
    public const string FlaggedByMeTip = "You flagged this pull request.";

    /// <summary>Who set auto-complete and, when the pull request names one, its merge strategy.</summary>
    public static string AutoCompleteLine(string setBy, PullRequestMergeStrategy? strategy) =>
        strategy is null or PullRequestMergeStrategy.Unknown
            ? $"Auto-complete set by {setBy}"
            : $"Auto-complete set by {setBy} ({MergeStrategyRules.Describe(strategy.Value)})";

    /// <summary>The pull request's merge queue standing in words (<see cref="MergeQueueState.Describe"/>); null when none.</summary>
    public static string? DescribeQueue(PullRequestSnapshot pr, DateTimeOffset now) => MergeQueueState.Of(pr)?.Describe(now);

    /// <summary>
    /// The row's tooltip: the full title, and the optional checks that failed (they do not turn the dot red, so the
    /// tooltip says it).
    /// </summary>
    public static string ToolTip(PullRequestSnapshot pr, IReadOnlyList<string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var failed = PullRequestRules.OptionalFailed(pr.Checks);
        var text = failed.Count == 0
            ? pr.Title
            : $"{pr.Title}\n{OptionalFailedText(failed.Count)}: {string.Join(", ", failed.Select(c => c.Name))}";
        return (tags ?? pr.Tags) is { Count: > 0 } shown ? $"{text}\nTags: {string.Join(", ", shown)}" : text;
    }

    private static string OptionalFailedText(int count) => count == 1 ? "1 optional check failed" : $"{count} optional checks failed";

    public static IReadOnlyList<PullRequestBadge> RowBadges(PullRequestSnapshot pr, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pr);

        // Abandoned: that alone, in the neutral tone; its review, checks and queue no longer mean anything.
        if (pr.State == PullRequestState.Abandoned)
        {
            return [AbandonedBadge(pr)];
        }

        var badges = new List<PullRequestBadge>();
        if (pr.HasConflicts)
        {
            badges.Add(new("Conflict", BadgeTone.Failed));
        }

        if (MergeQueueState.Of(pr) is { } queue)
        {
            badges.Add(new(queue.BadgeText, queue.Tone, queue.CompactText, ToolTip: queue.Describe(now)));
        }

        if (!pr.IsDraft)
        {
            switch (pr.ReviewState)
            {
                case ReviewState.Approved:
                    badges.Add(new("Approved", BadgeTone.Succeeded));
                    break;
                case ReviewState.ChangesRequested:
                    badges.Add(new("Changes requested", BadgeTone.Waiting, "Changes"));
                    break;
            }
        }

        if (pr.UnresolvedComments is { } comments and > 0)
        {
            badges.Add(new(Comments(comments), BadgeTone.Neutral, comments.ToString(CultureInfo.InvariantCulture), BadgeIcon.Comment,
                $"{comments} unresolved {(comments == 1 ? "comment" : "comments")}"));
        }

        if (pr.AutoCompleteSetBy is { } setBy)
        {
            badges.Add(new("Auto-complete", BadgeTone.Neutral, string.Empty, BadgeIcon.AutoComplete, $"Auto-complete set by {setBy}"));
        }

        if (pr.IsDraft)
        {
            badges.Add(new("Draft", BadgeTone.Draft));
        }

        return badges;
    }

    public static IReadOnlyList<PullRequestBadge> SummaryBadges(PullRequestSnapshot pr)
    {
        var badges = new List<PullRequestBadge>();
        // A pull request read by id may be closed: said first, as it decides what can still be done.
        if (pr.State == PullRequestState.Completed)
        {
            badges.Add(new("Completed", BadgeTone.Succeeded));
        }
        else if (pr.State == PullRequestState.Abandoned)
        {
            // Nothing more can happen to it: no checks, review or conflict badge, as on its row.
            return [AbandonedBadge(pr), .. pr.IsDraft ? [new PullRequestBadge("Draft", BadgeTone.Draft)] : Array.Empty<PullRequestBadge>()];
        }

        if (pr.IsDraft)
        {
            badges.Add(new("Draft", BadgeTone.Draft));
        }

        badges.Add(ChecksBadge(pr));
        badges.Add(pr.ReviewState switch
        {
            ReviewState.Approved => new("Approved", BadgeTone.Succeeded),
            ReviewState.ChangesRequested => new("Changes requested", BadgeTone.Waiting),
            ReviewState.Waiting => new("Waiting for reviews", BadgeTone.Neutral, ToolTip: WaitingForText(pr)),
        });
        if (pr.HasConflicts)
        {
            badges.Add(new("Conflict", BadgeTone.Failed));
        }

        return badges;
    }

    /// <summary>
    /// The detail header's checks badge: the summary of the blocking checks, with the optional ones that failed noted
    /// in a non-failed tone ("Checks passed · 1 optional failed").
    /// </summary>
    public static PullRequestBadge ChecksBadge(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var optionalFailed = PullRequestRules.OptionalFailed(pr.Checks);
        var note = optionalFailed.Count > 0 ? $" · {optionalFailed.Count} optional failed" : string.Empty;
        var tip = optionalFailed.Count > 0 ? $"{OptionalFailedText(optionalFailed.Count)}: {string.Join(", ", optionalFailed.Select(c => c.Name))}" : null;
        var onlyOptional = !pr.Checks.Any(c => c.IsBlocking);
        return pr.ChecksSummary switch
        {
            CheckState.Failed => new("Checks failed", BadgeTone.Failed),
            CheckState.Running => new("Checks running" + note, BadgeTone.Running, ToolTip: tip),
            CheckState.Waiting when onlyOptional && optionalFailed.Count > 0 => new(OptionalFailedText(optionalFailed.Count), BadgeTone.Waiting, ToolTip: tip),
            CheckState.Waiting => new("Checks waiting" + note, BadgeTone.Waiting, ToolTip: tip),
            CheckState.Succeeded => new("Checks passed" + note, optionalFailed.Count > 0 ? BadgeTone.Waiting : BadgeTone.Succeeded, ToolTip: tip),
            CheckState.None => new(pr.DetailsLoaded ? "No checks" : "Checks not loaded", BadgeTone.Neutral),
        };
    }

    private static string DescribeCheck(CheckState state) => state switch
    {
        CheckState.Succeeded => "passed",
        CheckState.Failed => "failed",
        CheckState.Running => "running",
        CheckState.Waiting => "waiting",
        CheckState.None => string.Empty,
    };

    /// <summary>A vote's colour and icon.</summary>
    public static StatusKind VoteStatus(int vote) => vote switch
    {
        > 0 => StatusKind.Succeeded,
        <= PullRequestRules.Rejected => StatusKind.Failed,
        < 0 => StatusKind.Waiting,
        _ => StatusKind.Neutral,
    };

    private static string Comments(int count) => count == 1 ? "1 comment" : $"{count} comments";
}
