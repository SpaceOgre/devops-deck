namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Invented pull requests for the gallery's "Pull request rows" section and <c>PullRequestRowLayoutTests</c>: no real
/// organisation, project or person. Each one shows a case the row must handle: a selected row, a hovered one, the
/// crowded case (a very long title, every badge, three tags, a target branch that is not the default, flagged by me), a
/// draft, one of mine (no author) without tags, one with five tags (the "+N" chip), flagged by me too, and an abandoned one
/// (greyed title, only its "Abandoned" badge although it had conflicts, a review and comments).
/// </summary>
public static class PullRequestRowSamples
{
    /// <summary>The time the samples' ages are counted from.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The person the gallery's avatar source has a picture for (<c>GalleryAvatars.WithPicture</c>).</summary>
    private const string PictureId = "gallery-picture";

    private const string PictureDescriptor = "aad.Z2FsbGVyeS1waWN0dXJl";

    /// <summary>A fresh row view model per sample, in the gallery's order (see the class summary).</summary>
    public static IReadOnlyList<PullRequestRowViewModel> Rows() => [.. Snapshots().Select(Row)];

    public static IReadOnlyList<PullRequestSnapshot> Snapshots() =>
    [
        Sample(4821, "Add retry budget to the export worker", "Sasha Sample", "orders-api", hoursAgo: 2) with
        {
            AuthorId = PictureId,
            AuthorDescriptor = PictureDescriptor,
            ReviewState = ReviewState.Approved,
            UnresolvedComments = 2,
            Tags = ["Backend", "Reliability"],
        },
        Sample(4817, "Move invoice totals to decimal arithmetic", "Ivo Sample", "billing-web", hoursAgo: 5) with
        {
            Checks = [new CheckSnapshot("Build", CheckState.Running, "required")],
            ChecksSummary = CheckState.Running,
            Tags = ["Frontend"],
        },
        Sample(4833, "Reconcile the ledger exports with the bank statements across every tenant, including the archived ones and the receipts that arrive late",
            "Robin Sample", "reconciliation-service", hoursAgo: 72) with
        {
            TargetBranch = "release/2026.12",
            HasConflicts = true,
            MergeQueue = new MergeQueuePlace(2, "inspection under way", IsPriority: false) { Sentence = "Car 2: inspection under way" },
            ReviewState = ReviewState.ChangesRequested,
            UnresolvedComments = 4,
            AutoCompleteSetBy = "Robin Sample",
            Checks = [new CheckSnapshot("Build", CheckState.Failed, "required")],
            ChecksSummary = CheckState.Failed,
            Tags = ["Reconciliation", "Backend", "Security"],
            Reviewers = [_flaggedByMe],
        },
        Sample(4824, "Dark theme tokens for the reporting view", "Tove Sample", "billing-web", hoursAgo: 26) with
        {
            IsDraft = true,
            Group = PullRequestGroup.Other,
            Tags = ["Frontend"],
        },
        Sample(4809, "Bump the HTTP client to the next major version", "Me Sample", "orders-api", hoursAgo: 6) with
        {
            CreatedByMe = true,
            Group = PullRequestGroup.CreatedByMe,
            UnresolvedComments = 1,
            Tags = [],
        },
        Sample(4846, "Index receipts by tenant", "Mika Sample", "search-indexer", hoursAgo: 0.5) with
        {
            TargetBranch = "develop",
            Tags = ["Backend", "Infra", "Search", "Performance", "Needs-review"],
            Reviewers = [_flaggedByMe],
        },
        Sample(4783, "Move the invoice footer into a component so every invoice layout shares one", "Noor Sample", "billing-web", hoursAgo: 146) with
        {
            Group = PullRequestGroup.Abandoned,
            State = PullRequestState.Abandoned,
            ClosedAt = Now.AddHours(-42),
            HasConflicts = true,
            ReviewState = ReviewState.ChangesRequested,
            UnresolvedComments = 3,
            Tags = ["Frontend"],
        },
    ];

    // Me, as a reviewer who flagged it: the row shows its flag.
    private static readonly ReviewerSnapshot _flaggedByMe = new("Me Sample", 0, IsRequired: false, IsGroup: false, IsMe: true, IsFlagged: true);

    private static PullRequestRowViewModel Row(PullRequestSnapshot snapshot)
    {
        var row = new PullRequestRowViewModel(snapshot.Id);
        row.Update(snapshot, Now);
        return row;
    }

    private static PullRequestSnapshot Sample(int id, string title, string author, string repository, double hoursAgo) => new(
        Id: id,
        Group: PullRequestGroup.NeedsMyReview,
        Title: title,
        RepositoryId: Guid.Empty,
        Repository: repository,
        RepositoryWebUrl: null,
        Author: author,
        CreatedByMe: false,
        SourceBranch: "feature/sample",
        TargetBranch: "main",
        CreatedAt: Now.AddHours(-hoursAgo),
        IsDraft: false,
        MyVote: 0,
        Reviewers: [],
        ReviewState: ReviewState.Waiting,
        Checks: [new CheckSnapshot("Build", CheckState.Succeeded, "required")],
        ChecksSummary: CheckState.Succeeded,
        UnresolvedComments: 0,
        AutoCompleteSetBy: null,
        HasConflicts: false,
        MergeQueue: null,
        Description: string.Empty,
        Completion: null,
        DetailsLoaded: true,
        AuthorId: "gallery-" + id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        AuthorDescriptor: "aad.gallery" + id.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
