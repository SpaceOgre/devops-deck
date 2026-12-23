using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// The connected project's repositories (<c>GET {project}/_apis/git/repositories</c>, one request), read once for
/// everything that needs them: the pull requests' default branches, the versioned repository's id, the profile editor's
/// list and Settings' local folders. One instance per connection (<see cref="For"/>), in memory only. A failed read
/// reaches everyone who waited for it and is not kept.
/// </summary>
public sealed class ProjectRepositories
{
    /// <summary>How old an answer may be for a list to choose from or a name to look up: a repository created since shows after it.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    private static readonly ConditionalWeakTable<ActiveConnection, ProjectRepositories> _shared = [];

    private readonly SharedRead<IReadOnlyList<GitRepositoryRef>> _read;

    private ProjectRepositories(ActiveConnection connection, TimeProvider time) =>
        _read = new(() => connection.Git.ListRepositoriesAsync(connection.Project, CancellationToken.None), time, MaxAge);

    /// <summary>The instance of <paramref name="connection"/>, created on first use.</summary>
    public static ProjectRepositories For(ActiveConnection connection, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        return _shared.GetValue(connection, c => new ProjectRepositories(c, time));
    }

    /// <summary>The repositories, read at most <see cref="MaxAge"/> ago.</summary>
    public Task<IReadOnlyList<GitRepositoryRef>> GetAsync(CancellationToken cancellationToken) => _read.GetAsync(cancellationToken);

    /// <summary>The repositories read now (a repository may be new), for the others too.</summary>
    public Task<IReadOnlyList<GitRepositoryRef>> ReadAsync(CancellationToken cancellationToken) => _read.ReadAsync(cancellationToken);

    /// <summary>The next one who asks gets a new read: F5 on a page that did not find its repository.</summary>
    public void Outdate() => _read.Outdate();
}
