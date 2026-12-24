using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>"New tag…" of a run: the dialog on the commit it built and its branch.</summary>
public static class TagPipelineRun
{
    public static ActionAvailability Check(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.PullRequestId is not null || run.SourceBranch.StartsWith("refs/pull/", StringComparison.OrdinalIgnoreCase)
            ? ActionAvailability.Unavailable("It built a pull request, whose commit is on no branch.")
            : StartOf(run) is null ? ActionAvailability.Unavailable("Azure DevOps does not say which commit of a repository here it built.")
            : ActionAvailability.Available;
    }

    /// <summary>Where the dialog starts; null for a run without a commit in Azure Repos.</summary>
    public static TagStart? StartOf(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Repository is { Type: BuildDefinitionRepository.AzureReposType } repository
            && Guid.TryParse(repository.Id, out var id) && GitClient.IsObjectId(run.Commit)
            // A run of a tag names no branch: the dialog starts on the default one, and says when that does not have the commit.
            ? new(id, run.SourceBranch.StartsWith(GitRefs.HeadsPrefix, StringComparison.Ordinal) ? GitRefs.Branch(run.SourceBranch) : null, run.Commit!)
            : null;
    }
}
