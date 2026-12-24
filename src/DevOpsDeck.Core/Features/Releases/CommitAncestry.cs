using System.Collections.Concurrent;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// "Does commit A contain commit B" on the versioned repository (A has B in its history): Diffs - Get between them, and A
/// contains B when their merge base is B itself (compared lower case; an inference, see "Quirks found"). A commit contains itself, without a request. One per connection
/// (<see cref="ReleaseLists.Ancestry"/>): answers never change, so each pair is asked once per run and kept in memory, never
/// in <c>snapshots.db</c>. The work item environments rule caps its checks at <see cref="MaxChecksPerSelection"/>
/// per selection.
/// </summary>
public sealed class CommitAncestry
{
    /// <summary>The most ancestry requests one selection may make.</summary>
    public const int MaxChecksPerSelection = 30;

    private readonly ActiveConnection _connection;
    private readonly ConcurrentDictionary<(string Holder, string Commit), Task<bool>> _answers = new();

    /// <param name="connection">The connection (its profile must have <c>versioning</c>).</param>
    public CommitAncestry(ActiveConnection connection) =>
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));

    /// <summary>How many pairs were asked of Azure DevOps (not counting answers kept or a commit against itself).</summary>
    public int Requests => _answers.Count;

    /// <summary>Whether the answer for the pair is already known (asking again costs nothing).</summary>
    public bool IsKnown(string holder, string commit) =>
        Same(holder, commit) || _answers.TryGetValue(Key(holder, commit), out var answer) && answer.IsCompletedSuccessfully;

    /// <summary>
    /// Whether <paramref name="holder"/> has <paramref name="commit"/> in its history; both 40 hex digit SHA-1s. The answer is
    /// shared by everyone who asks for the pair, so <paramref name="cancellationToken"/> ends only this caller's wait, never
    /// the request.
    /// </summary>
    public Task<bool> ContainsAsync(string holder, string commit, CancellationToken cancellationToken = default)
    {
        if (!GitClient.IsObjectId(holder) || !GitClient.IsObjectId(commit))
        {
            throw new ArgumentException("Both commits are named by their 40 hex digit SHA-1.");
        }

        if (Same(holder, commit))
        {
            return Task.FromResult(true);
        }

        if (_connection.Profile.Versioning is not { } versioning)
        {
            throw new InvalidOperationException("The connection's profile has no versioning section.");
        }

        var key = Key(holder, commit);
        var answer = _answers.GetOrAdd(key, k => AskAsync(versioning.Repository, k.Commit, k.Holder));
        if (answer.IsFaulted || answer.IsCanceled)
        {
            // A failed answer is not kept: the next selection asks again.
            _answers.TryRemove(new KeyValuePair<(string, string), Task<bool>>(key, answer));
        }
        else if (!answer.IsCompleted)
        {
            // With everyone gone, a failure has nobody to report to: seen here, so it is not logged as unobserved.
            _ = answer.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        return answer.WaitAsync(cancellationToken);
    }

    private async Task<bool> AskAsync(string repository, string commit, string holder)
    {
        try
        {
            var common = await _connection.Git.GetCommonCommitAsync(_connection.Project, repository, commit, holder, CancellationToken.None);
            return common is not null && Same(common, commit);
        }
        catch
        {
            _answers.TryRemove(Key(holder, commit), out _);
            throw;
        }
    }

    private static (string, string) Key(string holder, string commit) => (holder.ToLowerInvariant(), commit.ToLowerInvariant());

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
