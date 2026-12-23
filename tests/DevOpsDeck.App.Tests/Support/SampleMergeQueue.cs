using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>The invented merge queue of the fixtures and tests, the "release train": its profile section, and its statuses read.</summary>
internal static class SampleMergeQueue
{
    public const string Context = "release-train/position";

    public const string PriorityLabel = "express";

    public static MergeQueueSettings Settings { get; } = new(
        Context,
        PriorityLabel,
        "train-run",
        MergeQueueSettings.AutoComplete,
        "The train reads the label when it next leaves.",
        "Boarding is always by the last car.",
        "^next departure",
        [
            new("removed", State: "failed"),
            new("placed", @"^Car (?<place>\d+)(?<priority> express)?: (?<activity>.+)$"),
            new("waiting", "^On the platform, (?<activity>.+)$"),
            new("left", "^No ticket"),
        ]);

    /// <summary>One status of the queue with this text, read with <paramref name="settings"/> (<see cref="Settings"/> when null).</summary>
    public static MergeQueuePlace Read(string? text, GitStatusState state = GitStatusState.Pending, MergeQueueSettings? settings = null) =>
        MergeQueueStatus.Find([new GitPullRequestStatus(1, state, text, new("release-train", "position"), null, null)], settings ?? Settings)!;
}
