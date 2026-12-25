using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The pull requests a list of active ones had and has no more, and those read as closed: completed or abandoned, or no longer
/// mine. What a pane showed of them before may still say active, so they are not suggested. One per connection, in memory;
/// only the UI thread uses it.
/// </summary>
internal sealed class LetGoPullRequests
{
    private readonly Dictionary<string, HashSet<int>> _listed = [];
    private readonly HashSet<int> _gone = [];

    public static LetGoPullRequests For(ActiveConnection connection) => connection.Memory.Get(() => new LetGoPullRequests());

    public bool Has(int id) => _gone.Contains(id);

    /// <summary>The rows of <paramref name="list"/> are <paramref name="now"/>. One that another running list still has is not let go.</summary>
    public static void Read(ActiveConnection connection, string list, IEnumerable<PullRequestSnapshot> now)
    {
        var kept = For(connection);
        var ids = now.Select(p => p.Id).ToHashSet();
        if (kept._listed.TryGetValue(list, out var before))
        {
            var others = RunningPullRequests.Of(connection).Where(l => !l.IsAbandoned).ToList();
            kept._gone.UnionWith(before.Where(id => !ids.Contains(id) && others.TrueForAll(l => l.Find(id) is null)));
        }

        kept._gone.ExceptWith(ids);
        kept._listed[list] = ids;
    }

    /// <summary>A pull request was read by its id.</summary>
    public static void Read(ActiveConnection connection, PullRequestSnapshot read)
    {
        if (read.State == PullRequestState.Active)
        {
            For(connection)._gone.Remove(read.Id);
        }
        else
        {
            For(connection)._gone.Add(read.Id);
        }
    }
}
