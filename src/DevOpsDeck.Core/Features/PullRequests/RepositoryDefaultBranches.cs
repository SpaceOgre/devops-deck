using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Each repository's default branch, so a pull request row names its target branch only when it is not that default
/// (<see cref="PullRequestPresenter.TargetNote"/>). A pull request's <c>repository</c> is documented as a
/// <c>GitRepository</c>, which has <c>defaultBranch</c>, but the list's documented sample leaves it out; when an answer
/// carries it, it is used and nothing is read. Otherwise the project's repositories are read once
/// (<see cref="ProjectRepositories"/>, one request, which whoever needs them next uses too) and kept as a <see cref="DailyList{TStored, TKnown, TKey}"/>:
/// for a day, and read again for a repository created since at most once an hour. One instance per connection
/// (<see cref="For"/>), shared by the list loaders. A failed read is not an error: the rows fall back to "not <c>main</c>"
/// until the next read.
/// </summary>
public sealed class RepositoryDefaultBranches(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
{
    private static readonly ConditionalWeakTable<ActiveConnection, RepositoryDefaultBranches> _shared = [];

    private readonly DailyList<RepositoryDefaultBranchList, IReadOnlyDictionary<Guid, string>, Guid> _list = new(
        connection,
        store,
        time,
        SourceKey(connection),
        RepositoryDefaultsJsonContext.Default.RepositoryDefaultBranchList,
        () => ReadAsync(ProjectRepositories.For(connection, time)),
        stored => stored.Repositories.ToDictionary(r => r.Id, r => r.DefaultBranch),
        (known, id) => known.ContainsKey(id),
        new Dictionary<Guid, string>());

    /// <summary>The instance of <paramref name="connection"/>, created on first use.</summary>
    public static RepositoryDefaultBranches For(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.GetValue(connection, c => new RepositoryDefaultBranches(c, sync.Store, sync.Time));
    }

    /// <summary>The source key of the project's default branches in the snapshot store.</summary>
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"git/repositories/{connection.ProjectId:N}";
    }

    /// <summary>
    /// The default branch (without <c>refs/heads/</c>) of each repository of <paramref name="pullRequests"/> that is
    /// known: from the answer itself, else from the stored or newly read repositories. A repository not in the result
    /// is unknown.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, string>> ForAsync(IEnumerable<GitPullRequest> pullRequests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequests);
        var result = new Dictionary<Guid, string>();
        var needed = new HashSet<Guid>();
        foreach (var repository in pullRequests.Select(pr => pr.Repository).OfType<GitRepositoryRef>())
        {
            if (!string.IsNullOrEmpty(repository.DefaultBranch))
            {
                result[repository.Id] = PullRequestRules.BranchName(repository.DefaultBranch);
            }
            else
            {
                needed.Add(repository.Id);
            }
        }

        needed.ExceptWith(result.Keys);
        if (needed.Count == 0)
        {
            return result;
        }

        var known = await _list.GetAsync(needed, cancellationToken);
        foreach (var id in needed)
        {
            if (known.TryGetValue(id, out var branch))
            {
                result[id] = branch;
            }
        }

        return result;
    }

    private static async Task<RepositoryDefaultBranchList> ReadAsync(ProjectRepositories project)
    {
        var repositories = await project.ReadAsync(CancellationToken.None);
        return new RepositoryDefaultBranchList(
        [
            .. repositories
                .Where(r => !string.IsNullOrEmpty(r.DefaultBranch))
                .DistinctBy(r => r.Id)
                .Select(r => new RepositoryDefaultBranch(r.Id, PullRequestRules.BranchName(r.DefaultBranch))),
        ]);
    }
}

/// <summary>The default branches of a project's repositories, as stored.</summary>
/// <param name="Repositories">Each repository that has a default branch.</param>
public sealed record RepositoryDefaultBranchList(IReadOnlyList<RepositoryDefaultBranch> Repositories);

/// <summary>One repository's default branch.</summary>
/// <param name="Id">The repository id.</param>
/// <param name="DefaultBranch">The default branch without <c>refs/heads/</c>.</param>
public sealed record RepositoryDefaultBranch(Guid Id, string DefaultBranch);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(RepositoryDefaultBranchList))]
internal sealed partial class RepositoryDefaultsJsonContext : JsonSerializerContext;
