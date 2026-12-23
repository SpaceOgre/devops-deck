using DevOpsDeck.App.Features.PullRequests;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>An invented pull request snapshot to vary with <c>with</c>.</summary>
internal static class Snapshot
{
    public static readonly Guid Repository = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000501");

    public static PullRequestSnapshot Sample(bool mine = false) => new(
        42,
        mine ? PullRequestGroup.CreatedByMe : PullRequestGroup.NeedsMyReview,
        "Add a retry to the sample job",
        Repository,
        "sample-repo",
        "https://dev.azure.com/sample-org/Sample%20Project/_git/sample-repo",
        mine ? "Alex Example" : "Noor Sample",
        mine,
        "feature/retry",
        "main",
        new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero),
        false,
        mine ? null : 0,
        [],
        ReviewState.Waiting,
        [],
        CheckState.None,
        0,
        null,
        false,
        null,
        "Retries the job once.",
        null,
        true);
}
