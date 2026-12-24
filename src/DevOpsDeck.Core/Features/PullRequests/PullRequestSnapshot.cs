using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Which list a pull request is shown in.</summary>
public enum PullRequestGroup
{
    /// <summary>I opened it.</summary>
    CreatedByMe,

    /// <summary>I am a reviewer, have not voted, and it is not a draft.</summary>
    NeedsMyReview,

    /// <summary>I am a reviewer, but it is a draft or I already voted (or declined): the collapsed group.</summary>
    Other,

    /// <summary>In the list of every active pull request of the project ("All active"), whoever it involves.</summary>
    AllActive,

    /// <summary>
    /// Abandoned in the last <see cref="LoadPullRequests.AbandonedWindow"/>: the Pull requests page's "Abandoned" group, shown
    /// only while its filter's tick is on (<see cref="AbandonedPullRequestLists"/>).
    /// </summary>
    Abandoned,
}

/// <summary>Where the reviews stand.</summary>
public enum ReviewState
{
    /// <summary>Waiting for (more) approvals.</summary>
    Waiting,

    /// <summary>Approved, and no reviewer asks for changes.</summary>
    Approved,

    /// <summary>A reviewer rejected it or is waiting for the author.</summary>
    ChangesRequested,
}

/// <summary>The state of one check, or of all of them together (worst first: failed, running, waiting, succeeded).</summary>
public enum CheckState
{
    /// <summary>No checks, or not loaded.</summary>
    None,

    Succeeded,

    /// <summary>Queued or waiting for something to happen.</summary>
    Waiting,

    Running,

    Failed,
}

/// <summary>
/// One pull request as the slice keeps it (the query maps the DTOs to this; it is what the snapshot cache stores).
/// </summary>
/// <param name="Id">The pull request id.</param>
/// <param name="Group">The list it belongs in.</param>
/// <param name="Title">The title.</param>
/// <param name="RepositoryId">The repository id (writes go to the repository's path).</param>
/// <param name="Repository">The repository name.</param>
/// <param name="RepositoryWebUrl">The repository's page, for the browser link; null when Azure DevOps did not send it.</param>
/// <param name="Author">The author's name.</param>
/// <param name="CreatedByMe">Whether I am the author.</param>
/// <param name="SourceBranch">The source branch without <c>refs/heads/</c>.</param>
/// <param name="TargetBranch">The target branch without <c>refs/heads/</c>.</param>
/// <param name="CreatedAt">When it was opened.</param>
/// <param name="IsDraft">Whether it is a draft.</param>
/// <param name="MyVote">My vote, or null when I am not a reviewer by name (a group I am in may be).</param>
/// <param name="Reviewers">The reviewers and their votes.</param>
/// <param name="ReviewState">Where the reviews stand.</param>
/// <param name="Checks">The checks: blocking and optional policies (not the review rules) and posted statuses.</param>
/// <param name="ChecksSummary">All checks together.</param>
/// <param name="UnresolvedComments">Active or pending threads written by people; null when not loaded.</param>
/// <param name="AutoCompleteSetBy">Who set auto-complete, or null when it is not set.</param>
/// <param name="HasConflicts">Whether the merge has conflicts.</param>
/// <param name="MergeQueue">The merge queue's status, when the profile has a merge queue and the PR carries a status it understands.</param>
/// <param name="Description">The description; cut at about 400 characters by the list endpoint.</param>
/// <param name="Completion">How it is set to complete, kept so setting auto-complete keeps the author's choices.</param>
/// <param name="DetailsLoaded">Whether threads, statuses and policies were loaded (they are only for the rows shown).</param>
/// <param name="MergePolicy">
/// What the target branch's "Require a merge strategy" policy allows; null when it has none or policies were not loaded.
/// With <see cref="Completion"/> and the connection's default it gives the merge strategy auto-complete sends.
/// </param>
/// <param name="CreatorVoteCounts">
/// Whether the author's own approval counts toward the minimum-reviewer policy: false when an enabled one says it does
/// not, true when every enabled one says it does, null when there is none, it does not say, or policies were not loaded.
/// </param>
/// <param name="Tags">
/// Its active labels (tags) by name, as the answer carried them; null when it left <c>labels</c> out (the list is not
/// documented to send them), so the detail pane reads them for the selected row. Absent in snapshots cached before.
/// </param>
/// <param name="AuthorId">The author's identity id, for their picture; null when not sent or cached before it was kept.</param>
/// <param name="AutoCompleteSetById">The id of who set auto-complete, for their picture; null when unknown.</param>
/// <param name="AuthorDescriptor">
/// The author's subject descriptor, what their picture is read by; null when not sent or cached before it was kept
/// (initials until the next refresh).
/// </param>
/// <param name="AutoCompleteSetByDescriptor">The subject descriptor of who set auto-complete; null when unknown.</param>
/// <param name="RepositoryDefaultBranch">
/// The repository's default branch without <c>refs/heads/</c> (<see cref="RepositoryDefaultBranches"/>), so the row names
/// the target branch only when it differs; null when unknown (the row then falls back to "not <c>main</c>").
/// </param>
/// <param name="State">
/// Active, completed or abandoned: from the pull request's own <c>status</c>. The lists read active ones only; one read by
/// id (a tab beside, a mention) may be completed or abandoned, and then nothing that writes to it applies.
/// </param>
/// <param name="OthersComments">
/// On my own pull requests with their threads loaded: every comment shown (<see cref="PullRequestRules.IsShown(DevOpsDeck.AzureDevOps.Dtos.GitPullRequestCommentThread)"/>)
/// that someone else wrote, by thread and comment id, for the "comment on my pull request" notification; null otherwise
/// and in snapshots cached before.
/// </param>
public sealed record PullRequestSnapshot(
    int Id,
    PullRequestGroup Group,
    string Title,
    Guid RepositoryId,
    string Repository,
    string? RepositoryWebUrl,
    string Author,
    bool CreatedByMe,
    string SourceBranch,
    string TargetBranch,
    DateTimeOffset? CreatedAt,
    bool IsDraft,
    int? MyVote,
    IReadOnlyList<ReviewerSnapshot> Reviewers,
    ReviewState ReviewState,
    IReadOnlyList<CheckSnapshot> Checks,
    CheckState ChecksSummary,
    int? UnresolvedComments,
    string? AutoCompleteSetBy,
    bool HasConflicts,
    MergeQueuePlace? MergeQueue,
    string Description,
    CompletionSettings? Completion,
    bool DetailsLoaded,
    MergeStrategyPolicy? MergePolicy = null,
    bool? CreatorVoteCounts = null,
    IReadOnlyList<string>? Tags = null,
    string? AuthorId = null,
    string? AutoCompleteSetById = null,
    string? AuthorDescriptor = null,
    string? AutoCompleteSetByDescriptor = null,
    string? RepositoryDefaultBranch = null,
    IReadOnlyList<CommentMark>? OthersComments = null,
    PullRequestState State = PullRequestState.Active,
    IReadOnlyList<CheckSnapshot>? ReviewerPolicies = null,
    string? ReviewWaitingFor = null)
{
    /// <summary>
    /// The last merge attempt's result (<c>mergeStatus</c>): true when it merges cleanly, false on conflicts, null while
    /// not tried, queued, failed for another reason, or cached before it was kept. Azure DevOps sends no time for it.
    /// </summary>
    public bool? MergesCleanly { get; init; }

    /// <summary>The source branch's head (<c>lastMergeSourceCommit</c>): when it moves, commits and files are read again.</summary>
    public string? SourceCommit { get; init; }

    /// <summary>The commit a completed one was merged as (<c>lastMergeCommit</c>); null otherwise, and when cached before it was kept.</summary>
    public string? MergeCommit { get; init; }

    /// <summary>The source branch is in a fork (<c>forkSource</c>); false also when cached before it was kept.</summary>
    public bool IsFromFork { get; init; }

    // The full thread response this list read for the comment count. Map it only if a pane needs it, and keep it in memory.
    [JsonIgnore]
    internal Lazy<IReadOnlyList<PullRequestThread>>? ListedThreads { get; init; }

    /// <summary>
    /// Set when the list kept the details of an earlier read (<see cref="PullRequestDetailReads"/>): when their oldest part was
    /// read. Null when they were all read with the list, or none were. A pane never shows kept ones as its own: it reads them.
    /// </summary>
    public DateTimeOffset? DetailsReadAt { get; init; }

    /// <summary>
    /// As <see cref="DetailsReadAt"/>, for the statuses and evaluations alone: null also when the list kept only the threads
    /// and read these with it, so its checks are as new as the list.
    /// </summary>
    public DateTimeOffset? ChecksReadAt { get; init; }

    // Eligibility is established by a live read, never by a restored disk snapshot.
    internal bool IsConfirmedActive { get; init; }

    internal bool CompletionReadById { get; init; }

    /// <summary>Policies shown elsewhere that may get a check row for the per-PR auto-complete action.</summary>
    public IReadOnlyList<CheckSnapshot> AutoCompleteOnlyChecks { get; init; } = [];

    /// <summary>When it was completed or abandoned (<c>closedDate</c>); null while active, or cached before it was kept.</summary>
    public DateTimeOffset? ClosedAt { get; init; }

    /// <summary>Whether the description may have been cut by the list endpoint (it cuts at 400 characters).</summary>
    [JsonIgnore]
    public bool MayBeTruncated => Description.Length >= LoadPullRequests.ListDescriptionLimit;

    /// <summary>The signed-in user's own reviewer entry (not a group they belong to), or null when they are not a reviewer.</summary>
    [JsonIgnore]
    public ReviewerSnapshot? MyReviewerEntry => Reviewers.FirstOrDefault(r => r.IsMe && !r.IsGroup);

    /// <summary>Whether the signed-in user flagged it (their own reviewer entry's flag).</summary>
    [JsonIgnore]
    public bool FlaggedByMe => MyReviewerEntry is { IsFlagged: true };

    /// <summary>What an action on it is about, as its dialog says it: <c>orders-api · Add retries</c>.</summary>
    [JsonIgnore]
    public string About => $"{Repository} · {Title}";
}

/// <summary>A comment someone else wrote on my pull request: where it is and when, never what it says.</summary>
/// <param name="ThreadId">The thread's id.</param>
/// <param name="CommentId">The comment's id in its thread.</param>
/// <param name="PublishedAt">When it was written, if sent.</param>
/// <param name="Author">Who wrote it.</param>
public sealed record CommentMark(int ThreadId, int CommentId, DateTimeOffset? PublishedAt, string Author);

/// <summary>A reviewer and their vote.</summary>
/// <param name="Name">The name to show.</param>
/// <param name="Vote">10, 5, 0, -5 or -10.</param>
/// <param name="IsRequired">Whether the reviewer is required.</param>
/// <param name="IsGroup">Whether the reviewer is a group or team.</param>
/// <param name="IsMe">Whether the reviewer is me.</param>
/// <param name="Id">The reviewer's identity id, what their picture is kept by; null when not sent or cached before it was kept.</param>
/// <param name="Descriptor">The reviewer's subject descriptor, what their picture is read by; null when not sent.</param>
/// <param name="IsFlagged">Whether the reviewer flagged the pull request (false when not sent, or cached before it was kept).</param>
/// <param name="HasDeclined">Whether the reviewer declined to review it.</param>
public sealed record ReviewerSnapshot(
    string Name,
    int Vote,
    bool IsRequired,
    bool IsGroup,
    bool IsMe,
    string? Id = null,
    string? Descriptor = null,
    bool IsFlagged = false,
    bool HasDeclined = false);

/// <summary>One check: a branch policy or a posted status.</summary>
/// <param name="Name">The policy's or status's name.</param>
/// <param name="State">Its state.</param>
/// <param name="Detail">Required or optional, and a status's description.</param>
/// <param name="IsBlocking">
/// Whether it blocks completion: a policy whose configuration is blocking. Optional policies and statuses without a
/// policy are not; only blocking checks make the summary failed, running or waiting. True for checks cached before.
/// </param>
/// <param name="RunId">A build policy's run (its evaluation context's build id), or null.</param>
/// <param name="TargetUrl">A status's target URL (a status policy's: its status's latest post), as Azure DevOps gives it, or null.</param>
/// <param name="NoRunReason">A build policy without a run to open: why (not queued yet, expired, not known); null otherwise.</param>
/// <param name="RunIsNotCurrent">A build policy's run built older source than the pull request has now.</param>
/// <param name="EvaluationId">A policy's evaluation id (what Re-queue sends), or null for a status without a policy.</param>
/// <param name="IsBuild">A build validation policy: the only kind Re-queue acts on.</param>
/// <param name="IsExpired">A build policy whose build expired (its context's <c>isExpired</c>): it can be queued again.</param>
/// <param name="IsStatus">A status check: a status policy, or a status posted without one.</param>
public sealed record CheckSnapshot(
    string Name,
    CheckState State,
    string? Detail,
    bool IsBlocking = true,
    int? RunId = null,
    string? TargetUrl = null,
    string? NoRunReason = null,
    bool RunIsNotCurrent = false,
    Guid? EvaluationId = null,
    bool IsBuild = false,
    bool IsExpired = false,
    bool IsStatus = false)
{
    /// <summary>The configuration id of an enabled, applicable, nonblocking policy that has yet to pass.</summary>
    public int? OptionalPolicyConfigurationId { get; init; }

    /// <summary>A policy represented elsewhere that appears here only while auto-complete waits for it.</summary>
    public bool OnlyWhenAutoCompleteWaits { get; init; }

    /// <summary>When a build policy's evaluation completed (its <c>completedDate</c>), when sent: how fresh a finished build is.</summary>
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>A build check's pipeline (<c>buildDefinitionId</c>), to find a newer run of it.</summary>
    public int? PipelineId { get; init; }
}

/// <summary>
/// The merge queue's latest status on a pull request (the profile's status context), read with the profile's
/// <c>mergeQueue.statuses</c> (<see cref="MergeQueueReader"/>). Whether the pull request is in the queue at all also needs
/// its auto-complete and draft state: see <see cref="MergeQueueState.Of"/>, which every row, pane and the Merge queue page read it through.
/// </summary>
/// <param name="Place">The place in line (1 = next), or null while it is in the queue without one.</param>
/// <param name="Activity">What the queue is doing with it, the part of its text the profile names so; else the whole text.</param>
/// <param name="IsPriority">The queue's text says that it is priority.</param>
/// <param name="IsAsWritten">
/// The profile reads no place and no waiting from it: <paramref name="Activity"/> is the text as posted (or the status's
/// state when it has none).
/// </param>
/// <param name="IsFailed">The status's state is failed or error; only the profile says whether that is a removal.</param>
public sealed record MergeQueuePlace(int? Place, string Activity, bool IsPriority, bool IsAsWritten = false, bool IsFailed = false)
{
    /// <summary>What the status says about being in the queue; <see cref="MergeQueueStatusKind.InQueue"/> unless told.</summary>
    public MergeQueueStatusKind Kind { get; init; }

    /// <summary>The queue's text as posted, which is what rows and panes show; null when the queue has posted none.</summary>
    public string? Sentence { get; init; }

    /// <summary>It has a place, and the profile's <c>waitingActivity</c> says that it only waits for now.</summary>
    public bool IsWaitingItsTurn { get; init; }

    /// <summary>The profile does not say what puts a pull request in the queue (<c>mergeQueue.joinedBy</c>), so nothing is said of joining.</summary>
    public bool IsJoiningUnsaid { get; init; }

    /// <summary>The status's state is succeeded.</summary>
    public bool IsSucceeded { get; init; }

    /// <summary>
    /// When the queue posted its latest status, so since when that has been its latest word. Null when not sent, or cached
    /// before it was kept.
    /// </summary>
    public DateTimeOffset? Since { get; init; }

    /// <summary>The queue run that posted the status (its <c>targetUrl</c>), opened in the browser; null when none.</summary>
    public string? RunUrl { get; init; }

    /// <summary>The iteration the status was posted on, when the queue posted it on one (kept, not compared yet).</summary>
    public int? IterationId { get; init; }

    /// <summary>
    /// Whether the pull request carries the profile's priority label (active, name compared without case); null when its
    /// labels were not in the answer (a pull request read by id).
    /// </summary>
    public bool? HasPriorityLabel { get; init; }

    /// <summary>
    /// The priority label's id on this pull request (from its labels), so Remove priority deletes it by id; null when it
    /// does not carry the label or its labels were not read.
    /// </summary>
    public string? PriorityLabelId { get; init; }

    /// <summary>
    /// When it joined the queue: the published date of the last system thread that set auto-complete on it. Null when no
    /// such thread was found or its threads were not read (the Merge queue page reads them; nothing else does): the
    /// page's order and age then fall back to the creation date and say so.
    /// </summary>
    public DateTimeOffset? Joined { get; init; }

    /// <summary>A read the Merge queue page needed for it failed (its statuses or its threads): what is missing is not known.</summary>
    public bool ReadFailed { get; init; }

    /// <summary>The queue has priority on it: its text says so, or it carries the priority label.</summary>
    public bool HasPriority => IsPriority || HasPriorityLabel == true;
}

/// <summary>What the queue's latest status says about being in the queue.</summary>
public enum MergeQueueStatusKind
{
    /// <summary>A place, waiting, or a text the profile does not describe: in the queue as far as the status goes.</summary>
    InQueue,

    /// <summary>The profile says that this status means removed.</summary>
    Removed,

    /// <summary>The profile says that this status means the pull request left the queue.</summary>
    NotInQueue,

    /// <summary>The queue has posted nothing (or nothing set) on it.</summary>
    NoStatus,

    /// <summary>Its statuses could not be read: where it stands is not known.</summary>
    NotRead,
}

/// <summary>How a pull request completes, as it was last set.</summary>
/// <param name="MergeStrategy">The merge strategy, or null for Azure DevOps's default.</param>
/// <param name="DeleteSourceBranch">Delete the source branch.</param>
/// <param name="TransitionWorkItems">Move linked work items on.</param>
public sealed record CompletionSettings(PullRequestMergeStrategy? MergeStrategy, bool? DeleteSourceBranch, bool? TransitionWorkItems)
{
    public IReadOnlyList<int>? AutoCompleteIgnoreConfigIds { get; init; }

    public string? MergeCommitMessage { get; init; }

    public bool? SquashMerge { get; init; }

    public bool HasPolicyBypass { get; init; }

    internal static CompletionSettings From(GitPullRequestCompletionOptions options) =>
        new(options.MergeStrategy, options.DeleteSourceBranch, options.TransitionWorkItems)
        {
            AutoCompleteIgnoreConfigIds = options.AutoCompleteIgnoreConfigIds,
            MergeCommitMessage = options.MergeCommitMessage,
            SquashMerge = options.SquashMerge,
            HasPolicyBypass = options.BypassPolicy == true || !string.IsNullOrEmpty(options.BypassReason),
        };

    internal GitPullRequestCompletionOptions ToOptions() =>
        new(MergeStrategy, DeleteSourceBranch, TransitionWorkItems, MergeCommitMessage)
        {
            AutoCompleteIgnoreConfigIds = AutoCompleteIgnoreConfigIds,
            SquashMerge = SquashMerge,
        };
}

/// <summary>One list's pull requests, as cached.</summary>
/// <param name="Items">The pull requests, newest first.</param>
/// <param name="MayHaveMore">
/// The list stopped at its cap (All active: <see cref="LoadPullRequests.MaxAllActive"/>), so more may exist; false in lists
/// cached before.
/// </param>
/// <param name="LookedAt">
/// The merge queue's read only: how many active pull requests it looked at, and in how many repositories; null in other
/// lists and in a queue cached before.
/// </param>
public sealed record PullRequestList(IReadOnlyList<PullRequestSnapshot> Items, bool MayHaveMore = false, PullRequestsLookedAt? LookedAt = null);

/// <summary>What a read across the project looked at (the merge queue's): from the list's answer, no request of its own.</summary>
/// <param name="PullRequests">The active pull requests read.</param>
/// <param name="Repositories">The repositories they are in.</param>
public sealed record PullRequestsLookedAt(int PullRequests, int Repositories);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(PullRequestList))]
internal sealed partial class PullRequestsJsonContext : JsonSerializerContext;

/// <summary>A pull request's status, as the slice shows it.</summary>
public enum PullRequestState
{
    Active,
    Completed,
    Abandoned,
}
