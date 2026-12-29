using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.Phone.Lists;

/// <summary>What keeps a pull request of mine from being completed and waits for me, the worst first.</summary>
public enum PullRequestStop
{
    Conflicts,
    ChecksFailed,
    ChecksExpired,
    Rejected,
    WaitsForAuthor,
}

/// <summary>A pull request in a list. All of it is what may be stored: ids, titles, states, names and dates.</summary>
/// <param name="Id">The number.</param>
/// <param name="Title">The title.</param>
/// <param name="Author">Who opened it.</param>
/// <param name="AuthorId">Their identity id.</param>
/// <param name="Repository">The repository's name.</param>
/// <param name="Status">The icon in front: the checks, or a conflict.</param>
/// <param name="Badge">The one thing to know about it, or null.</param>
/// <param name="BadgeStatus">The badge's colour.</param>
/// <param name="CreatedAt">When it was opened.</param>
public sealed record PullRequestRow(
    int Id, string Title, string Author, string? AuthorId, string Repository, StatusKind Status, string? Badge, StatusKind BadgeStatus, DateTimeOffset? CreatedAt)
{
    /// <summary>The author, with what their picture is read by; only in rows just read.</summary>
    [JsonIgnore]
    public PersonKey Person
    {
        get => field ?? new PersonKey(AuthorId, Author);
        init;
    }

    /// <summary>What it waits for me with; null when nothing is known to, also in a row stored by an older version.</summary>
    public PullRequestStop? Stop { get; init; }

    /// <summary>
    /// Approved and nothing left to stop it (<see cref="ReadyToComplete"/>). Never stored: only a row read in this run of
    /// the app says so.
    /// </summary>
    [JsonIgnore]
    public bool IsReady { get; init; }

    /// <summary>
    /// Whether it is stuck or ready is known: its checks and comments were read, or it is a draft, which is neither.
    /// Never stored.
    /// </summary>
    [JsonIgnore]
    public bool IsDetailed { get; init; }

    /// <summary>What the filter looks at: the pull request as it was read. Only in rows just read; never stored.</summary>
    [JsonIgnore]
    public PullRequestSnapshot? Facts { get; init; }

    public static PullRequestRow Of(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var (badge, tone) = BadgeOf(pr);
        return new(pr.Id, pr.Title, pr.Author, pr.AuthorId, pr.Repository, PullRequestRules.RowStatus(pr), badge, tone, pr.CreatedAt)
        {
            Person = PullRequestPresenter.Author(pr),
            Facts = pr,
            Stop = StopOf(pr),
            IsReady = ReadyToComplete(pr),
            IsDetailed = pr.DetailsLoaded || pr.IsDraft,
        };
    }

    // A draft waits for nobody, and what only others can end (checks that run, votes that are missing) is not said.
    private static PullRequestStop? StopOf(PullRequestSnapshot pr) =>
        !pr.CreatedByMe || pr.IsDraft || pr.State != PullRequestState.Active ? null
        : pr.HasConflicts ? PullRequestStop.Conflicts
        : pr.ChecksSummary == CheckState.Failed ? PullRequestStop.ChecksFailed
        : pr.Checks.Any(c => c is { IsBlocking: true, IsExpired: true }) ? PullRequestStop.ChecksExpired
        : pr.ReviewState != ReviewState.ChangesRequested ? null
        : PullRequestRules.WaitsForAuthor(pr) ? PullRequestStop.WaitsForAuthor
        : PullRequestStop.Rejected;

    /// <summary>
    /// Whether <paramref name="pr"/>, one of mine, can be completed now. Said only when all it rests on was read: its
    /// threads, statuses and policy evaluations in this read; a merge that was tried and is clean; approved, so that every
    /// reviewer policy that blocks has passed; every other blocking check succeeded; no comment open, which a policy may
    /// demand; and nobody set auto-complete, which would finish it (a merge queue is joined so as well).
    /// </summary>
    internal static bool ReadyToComplete(PullRequestSnapshot pr) =>
        pr is
        {
            CreatedByMe: true,
            IsDraft: false,
            State: PullRequestState.Active,
            DetailsLoaded: true,
            DetailsReadAt: null,
            AutoCompleteSetBy: null,
            MergeQueue: null,
            MergesCleanly: true,
            HasConflicts: false,
            ReviewState: ReviewState.Approved,
            UnresolvedComments: 0,
        }
        && pr.Checks.Where(c => c.IsBlocking).All(c => c is { State: CheckState.Succeeded, IsExpired: false });

    // One badge has room: what stops it first, then what waits, then what is good, then what was said. All active reads no
    // policies, so a row there never says "Approved": the votes alone do not tell.
    private static (string? Text, StatusKind Status) BadgeOf(PullRequestSnapshot pr) =>
        pr.IsDraft ? ("Draft", StatusKind.Neutral)
        : pr.HasConflicts ? ("Conflict", StatusKind.Failed)
        : pr.ChecksSummary == CheckState.Failed ? ("Check failed", StatusKind.Failed)
        : pr.ReviewState == ReviewState.ChangesRequested ? ("Changes requested", StatusKind.Waiting)
        : pr.ChecksSummary == CheckState.Waiting && OnlyOptionalFailed(pr) ? ("Optional check failed", StatusKind.Waiting)
        : pr.ChecksSummary == CheckState.Waiting ? ("Checks waiting", StatusKind.Waiting)
        : pr.ChecksSummary == CheckState.Running ? ("Checks running", StatusKind.Running)
        : pr.ReviewState == ReviewState.Approved && pr.Group != PullRequestGroup.AllActive ? ("Approved", StatusKind.Succeeded)
        : pr.UnresolvedComments is > 0 and var n ? (n == 1 ? "1 comment" : $"{n} comments", StatusKind.Neutral)
        : (null, StatusKind.Neutral);

    // The summary of a failed optional check, when no other check blocks, is "waiting" too: nothing runs, and nothing will.
    private static bool OnlyOptionalFailed(PullRequestSnapshot pr) =>
        PullRequestRules.OptionalFailed(pr.Checks).Count > 0 && !pr.Checks.Any(c => c.IsBlocking);
}

/// <summary>A work item in a list. All of it is what may be stored: ids, titles, states and names.</summary>
/// <param name="Id">The number.</param>
/// <param name="Type">Its type (<c>Task</c>).</param>
/// <param name="Title">The title.</param>
/// <param name="State">The state's name.</param>
/// <param name="Status">The state's category, for its colour when it has none of its own.</param>
/// <param name="StateColour">The state's colour as Azure DevOps gives it (<c>#007ACC</c>), or null.</param>
/// <param name="TypeColour">The type's colour, or null.</param>
public sealed record WorkItemRow(int Id, string Type, string Title, string State, StatusKind Status, string? StateColour, string? TypeColour)
{
    [JsonIgnore]
    public string Icon => WorkItemRules.IconKey(Type);

    /// <summary>
    /// Its state is in progress or resolved, as the process has it; null when not known: a row stored by an older version,
    /// or one that is not of the lists.
    /// </summary>
    public bool? IsStarted { get; init; }

    /// <summary>My work items that are not done, those worked on first.</summary>
    public static IReadOnlyList<WorkItemRow> Mine(WorkItemList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Items
            .Select(i => (Item: i, States: WorkItemRules.StatesOf(list, i.Type)))
            .Select(i => (i.Item, i.States, Category: WorkItemRules.CategoryOf(i.States, i.Item.State)))
            .Where(i => i.Category is not (WorkItemStateCategory.Completed or WorkItemStateCategory.Removed))
            .OrderByDescending(i => i.Category is WorkItemStateCategory.InProgress or WorkItemStateCategory.Resolved)
            .ThenByDescending(i => i.Item.ChangedAt)
            .Select(i => new WorkItemRow(i.Item.Id, i.Item.Type, i.Item.Title, i.Item.State, WorkItemRules.Status(i.Category),
                WorkItemRules.ColourOf(i.States, i.Item.State)?.ToString(), WorkItemRules.TypeColourOf(list, i.Item.Type)?.ToString())
            {
                IsStarted = i.Category is WorkItemStateCategory.InProgress or WorkItemStateCategory.Resolved,
            })];
    }

    public static WorkItemRow Of(LinkedWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new(item.Id, item.Snapshot.Type, item.Title, item.State, item.StateStatus, item.StateColour?.ToString(), item.TypeColour?.ToString());
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, Converters =
    [
        typeof(Storage.StoredName<StatusKind>),
        typeof(Storage.StoredName<PullRequestStop>),
    ])]
[JsonSerializable(typeof(IReadOnlyList<PullRequestRow>))]
[JsonSerializable(typeof(IReadOnlyList<WorkItemRow>))]
internal sealed partial class RowsJsonContext : JsonSerializerContext;
