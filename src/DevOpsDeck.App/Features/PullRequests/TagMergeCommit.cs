using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>"New tag…" of a completed pull request: the dialog on its merge commit and target branch.</summary>
public static class TagMergeCommit
{
    public static ActionAvailability Check(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.State != PullRequestState.Completed ? ActionAvailability.Unavailable("Only a completed pull request has a commit on its target branch.")
            : StartOf(pr) is null ? ActionAvailability.Unavailable("Azure DevOps does not say which commit it was merged as.")
            : ActionAvailability.Available;
    }

    /// <summary>Where the dialog starts; null while there is no merge commit.</summary>
    public static TagStart? StartOf(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.State == PullRequestState.Completed && GitClient.IsObjectId(pr.MergeCommit) ? new(pr.RepositoryId, pr.TargetBranch, pr.MergeCommit!) : null;
    }
}
