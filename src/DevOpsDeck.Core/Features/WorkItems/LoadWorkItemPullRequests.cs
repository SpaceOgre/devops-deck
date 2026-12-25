using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What the pane knows of one pull request a work item links.</summary>
public enum LinkedPullRequestState
{
    /// <summary>Not read yet: its read is on its way.</summary>
    Reading,

    /// <summary>Read: open, not a draft.</summary>
    Active,

    /// <summary>Read: open, a draft.</summary>
    Draft,

    /// <summary>Read: completed (merged).</summary>
    Completed,

    /// <summary>Read: abandoned (never merged).</summary>
    Abandoned,

    /// <summary>In another project: not read.</summary>
    OtherProject,

    /// <summary>Past <see cref="LoadWorkItemPullRequests.MaxReads"/>: not read.</summary>
    NotRead,

    /// <summary>Its read failed (<see cref="LinkedPullRequest.Error"/>).</summary>
    ReadFailed,
}

/// <summary>One pull request link of a work item, read or not.</summary>
/// <param name="Artifact">The link.</param>
public closed record LinkedPullRequest(GitArtifact Artifact)
{
    /// <summary>What is known of it.</summary>
    public LinkedPullRequestState State => this switch
    {
        Reading => LinkedPullRequestState.Reading,
        Read read => StateOf(read.Found),
        OtherProject => LinkedPullRequestState.OtherProject,
        NotRead => LinkedPullRequestState.NotRead,
        Failed => LinkedPullRequestState.ReadFailed,
    };

    /// <summary>The read, when it was read.</summary>
    public GitPullRequest? PullRequest => this is Read read ? read.Found : null;

    /// <summary>Why its read failed.</summary>
    public string? Error => this is Failed failed ? failed.Why : null;

    public int Id => Artifact.PullRequestId!.Value;

    /// <summary><c>!4790</c>.</summary>
    public string Label => $"!{Id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Its repository's name, when read.</summary>
    public string? Repository => PullRequest?.Repository?.Name;

    /// <summary>The state of a read pull request.</summary>
    public static LinkedPullRequestState StateOf(GitPullRequest pullRequest)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        return pullRequest.Status switch
        {
            PullRequestStatus.Completed => LinkedPullRequestState.Completed,
            PullRequestStatus.Abandoned => LinkedPullRequestState.Abandoned,
            _ when pullRequest.IsDraft => LinkedPullRequestState.Draft,
            _ => LinkedPullRequestState.Active,
        };
    }

    /// <summary>Being read.</summary>
    public sealed record Reading(GitArtifact Artifact) : LinkedPullRequest(Artifact);

    /// <summary>Read.</summary>
    public sealed record Read(GitArtifact Artifact, GitPullRequest Found) : LinkedPullRequest(Artifact);

    /// <summary>In another project: not read.</summary>
    public sealed record OtherProject(GitArtifact Artifact) : LinkedPullRequest(Artifact);

    /// <summary>Past <see cref="LoadWorkItemPullRequests.MaxReads"/>: not read.</summary>
    public sealed record NotRead(GitArtifact Artifact) : LinkedPullRequest(Artifact);

    /// <summary>Its read failed.</summary>
    public sealed record Failed(GitArtifact Artifact, string Why) : LinkedPullRequest(Artifact);
}

/// <summary>
/// Reads the pull requests a work item links, for the pane's Pull requests section and its Environments section: one Get
/// Pull Request By Id each, whatever their repository in the project, at most <see cref="RequestGate.PerRefresh"/> at once;
/// the section reads the first <see cref="MaxReads"/> in link order, and the Environments section reads the rest of those
/// it needs (<see cref="ReadRemainingAsync"/>: every one in the versioned repository, uncapped, as it always did). One in
/// another project is not read. A read that fails, for whatever reason, keeps its row. What was read is kept with the
/// item's pane data while its revision stays.
/// </summary>
public static class LoadWorkItemPullRequests
{
    /// <summary>The most pull requests the section reads for one selection; the rest are listed by id, "not read".</summary>
    public const int MaxReads = 20;

    /// <summary>How old a read may be when the item is selected again before it is read again (a pull request's state changes without the item's revision changing).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    /// <summary>The item's pull request links, each once, in the order it lists them (its commit links are not among them).</summary>
    public static IReadOnlyList<GitArtifact> LinksOf(WorkItemGitLinks links)
    {
        ArgumentNullException.ThrowIfNull(links);
        return [.. links.Artifacts.Where(a => a.Kind == GitArtifactKind.PullRequest)];
    }

    /// <summary>What shows before any read: each link as it will be read (reading), not read (another project, past the cap).</summary>
    public static IReadOnlyList<LinkedPullRequest> Before(IReadOnlyList<GitArtifact> links, Guid projectId)
    {
        ArgumentNullException.ThrowIfNull(links);
        var reads = 0;
        return [.. links.Select(link =>
            link.ProjectId != projectId ? new LinkedPullRequest.OtherProject(link)
            : reads++ < MaxReads ? new LinkedPullRequest.Reading(link)
            : (LinkedPullRequest)new LinkedPullRequest.NotRead(link))];
    }

    /// <summary>
    /// Reads every link <see cref="Before"/> marks as reading, at most <see cref="RequestGate.PerRefresh"/> at once, calling
    /// <paramref name="read"/> with each answer's index as it comes in; the whole list once done. Only a stop (its token)
    /// ends it without a list: any failure of a read, a timeout included, is that row's "could not be read". Unless
    /// <paramref name="ends"/> says of the failure that asking for the others is no use: then the whole read fails with it.
    /// </summary>
    public static async Task<IReadOnlyList<LinkedPullRequest>> ReadAsync(
        ActiveConnection connection,
        IReadOnlyList<GitArtifact> links,
        Action<int, LinkedPullRequest>? read,
        CancellationToken cancellationToken,
        Func<Exception, bool>? ends = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var list = Before(links, connection.ProjectId).ToArray();
        await ReadEachAsync(connection, list, LinkedPullRequestState.Reading, null, read, ends, cancellationToken);
        return list;
    }

    /// <summary>
    /// For the Environments section: reads the links the section left unread past its cap (<see cref="LinkedPullRequestState.NotRead"/>)
    /// that are in <paramref name="versionedRepository"/>, or every one in the project while that is not known: the same
    /// reads it made before the section existed, with no cap. Gives <paramref name="pullRequests"/> itself when there is
    /// nothing to read.
    /// </summary>
    public static async Task<IReadOnlyList<LinkedPullRequest>> ReadRemainingAsync(
        ActiveConnection connection,
        IReadOnlyList<LinkedPullRequest> pullRequests,
        Guid? versionedRepository,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pullRequests);
        if (!pullRequests.Any(p => NeededByEnvironments(p, versionedRepository)))
        {
            return pullRequests;
        }

        var list = pullRequests.ToArray();
        await ReadEachAsync(connection, list, LinkedPullRequestState.NotRead, versionedRepository, null, null, cancellationToken);
        return list;
    }

    private static bool NeededByEnvironments(LinkedPullRequest pullRequest, Guid? versionedRepository) =>
        pullRequest.State == LinkedPullRequestState.NotRead
        && (versionedRepository is not { } repository || pullRequest.Artifact.RepositoryId == repository);

    private static async Task ReadEachAsync(
        ActiveConnection connection,
        LinkedPullRequest[] list,
        LinkedPullRequestState state,
        Guid? versionedRepository,
        Action<int, LinkedPullRequest>? read,
        Func<Exception, bool>? ends,
        CancellationToken cancellationToken)
    {
        var indexes = Enumerable.Range(0, list.Length)
            .Where(i => state == LinkedPullRequestState.Reading ? list[i].State == state : NeededByEnvironments(list[i], versionedRepository))
            .ToList();
        using var gate = new RequestGate(RequestGate.PerRefresh);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await Task.WhenAll(indexes.Select(async index =>
        {
            var answer = await ReadOneAsync(connection, gate, list[index], ends, stop);
            cancellationToken.ThrowIfCancellationRequested();
            list[index] = answer;
            read?.Invoke(index, answer);
        }));
    }

    private static async Task<LinkedPullRequest> ReadOneAsync(
        ActiveConnection connection, RequestGate gate, LinkedPullRequest link, Func<Exception, bool>? ends, CancellationTokenSource stop)
    {
        try
        {
            var pullRequest = await gate.RunAsync(ct => connection.Git.GetPullRequestAsync(connection.Project, link.Id, ct), stop.Token);
            return new LinkedPullRequest.Read(link.Artifact, pullRequest);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (ends?.Invoke(exception) == true)
        {
            await stop.CancelAsync();
            throw;
        }
        catch (OperationCanceledException)
        {
            // Not our stop: the request timed out.
            return new LinkedPullRequest.Failed(link.Artifact, "Azure DevOps did not answer in time.");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new LinkedPullRequest.Failed(link.Artifact, exception.Message);
        }
    }
}
