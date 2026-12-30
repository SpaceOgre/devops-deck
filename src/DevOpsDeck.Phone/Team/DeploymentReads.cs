using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Team;

/// <summary>What the last look before a deployment reads on the phone: always from Azure DevOps, right then.</summary>
/// <param name="now">The team's pages of now; null while there is none, or nothing may be started.</param>
/// <param name="answered">What the app answered approvals with.</param>
/// <param name="time">The clock.</param>
internal sealed class DeploymentReads(Func<TeamPages?> now, AnsweredApprovals answered, TimeProvider time) : IDeploymentReads
{
    public ActiveConnection? Connection => now()?.Connection;

    public async Task<TargetsAgain> TargetsAsync(bool isOnProduction, CancellationToken cancellationToken)
    {
        if (now() is not { Connection: var connection, Deployments: { } page })
        {
            return new TargetsNotRead("There is no team profile with deploy targets any more.");
        }

        try
        {
            var started = StartedRuns.For(connection);
            var round = new ApprovalRound(connection, time);
            var list = await LoadDeployments.RunAsync(connection, page.Runs.Value?.List, started, cancellationToken, () => round);
            return list.IsPartial
                ? new TargetsNotRead("A part of the deployments could not be read.")
                : new TargetsRead(DeploymentOverlay.TargetsOf(list, connection.Profile, started, answered.Answer));
        }
        catch (AdoApiException ex)
        {
            return new TargetsNotRead(Trouble.Of(ex, ReadSubject.Deployments, time).Text);
        }
    }

    // The pipeline's repository too: it may build another one since.
    public async Task<BranchAgain> BranchAsync(string branch, CancellationToken cancellationToken)
    {
        if (now() is not { Connection: { Profile.Deployments.Deploy: { } deploy } connection })
        {
            return new BranchNotRead("The team profile has no deploy pipeline any more.");
        }

        var reader = new DeployBranches(connection, deploy.Pipeline, isOwnProjectOnly: true);
        var subject = ReadSubject.DeployPipeline;
        try
        {
            switch (await reader.RepositoryAsync(cancellationToken))
            {
                case PipelineRepository.NotReadable { Problem: var problem }:
                    return new BranchNotRead(problem);
                case PipelineRepository.InAzureRepos { Id: var id }:
                    subject = ReadSubject.DeployBranches;
                    return await reader.HeadAsync(id, branch, cancellationToken) is { Commit: var commit } ? new BranchAt(commit) : new BranchGone();
                default:
                    throw new System.Diagnostics.UnreachableException();
            }
        }
        catch (AdoApiException ex)
        {
            return new BranchNotRead(Trouble.Of(ex, subject, time).Text);
        }
    }

    public async Task<TagAgain> TagAsync(string tag, CancellationToken cancellationToken)
    {
        if (now() is not { Connection: { Profile.Versioning: { } versioning } connection })
        {
            return new TagNotRead("The team profile does not say how versions are tagged any more.");
        }

        try
        {
            // The name is a prefix there: v2.8.1 finds v2.8.10 too.
            var tags = await connection.Git.ListTagsAsync(connection.Project, versioning.Repository, tag, cancellationToken: cancellationToken);
            return tags.FirstOrDefault(t => string.Equals(GitRefs.Tag(t.Name), tag, StringComparison.Ordinal)) switch
            {
                { CommitId: { Length: > 0 } commit } => new TagAt(commit),
                { } => new TagNotRead("Azure DevOps did not say which commit it names."),
                null => new TagGone(),
            };
        }
        catch (AdoApiException ex)
        {
            return new TagNotRead(Trouble.Of(ex, ReadSubject.Versions, time).Text);
        }
    }

    public async Task<RunAgain> RunAsync(int run, CancellationToken cancellationToken)
    {
        if (now() is not { Connection: { } connection })
        {
            return new RunNotRead("The project is not connected any more.");
        }

        try
        {
            return await LoadDeployments.RunAgainAsync(connection, run, cancellationToken) is { } read ? new RunAt(read) : new RunGone();
        }
        catch (AdoApiException ex)
        {
            return new RunNotRead(Trouble.Of(ex, ReadSubject.Deployments, time).Text);
        }
    }
}
