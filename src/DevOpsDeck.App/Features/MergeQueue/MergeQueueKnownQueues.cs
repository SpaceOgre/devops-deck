using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// The queues (repository → target branch) the page keeps as groups when they hold nothing, per connection: those it has
/// seen hold a pull request since the connection was made (the cached queue shown at start counts), and the queue chosen
/// in settings (<see cref="AddChosen"/>, seen or not). Kept in memory only, across the page's leases; a new connection (a
/// restart, Clear stored lists, Settings › Team profile's Apply) starts with none but the chosen one. The user can forget an
/// empty one (<see cref="Forget"/>). Nothing is read for it: Azure DevOps has no list of a merge queue's queues, the
/// profile's <c>mergeQueue</c> names none, and whether a repository or branch still exists is not in the queue's read.
/// </summary>
public sealed class MergeQueueKnownQueues
{
    private static readonly ConditionalWeakTable<ActiveConnection, MergeQueueKnownQueues> _all = new();

    private readonly Dictionary<string, (MergeQueueName Name, bool Seen)> _queues = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The known queues of <paramref name="connection"/>, kept as long as the connection.</summary>
    public static MergeQueueKnownQueues For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _all.GetValue(connection, _ => new MergeQueueKnownQueues());
    }

    /// <summary>The user hid the line saying that the profile does not describe the queue's texts.</summary>
    public bool IsNotDescribedHidden { get; set; }

    /// <summary>The queues known, in no order (the groups sort them).</summary>
    public IReadOnlyList<MergeQueueName> All
    {
        get
        {
            lock (_queues)
            {
                return [.. _queues.Values.Select(q => q.Name)];
            }
        }
    }

    /// <summary>Remembers <paramref name="names"/> as seen holding a pull request (a name already known keeps its first spelling).</summary>
    public void Add(IEnumerable<MergeQueueName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        lock (_queues)
        {
            foreach (var name in names)
            {
                _queues[name.Key] = (_queues.TryGetValue(name.Key, out var known) ? known.Name : name, true);
            }
        }
    }

    /// <summary>Remembers the chosen queue, not yet seen holding anything (it may be gone: a renamed repository, a deleted branch).</summary>
    public void AddChosen(MergeQueueName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (_queues)
        {
            _queues.TryAdd(name.Key, (name, false));
        }
    }

    /// <summary>Whether the queue named <paramref name="key"/> has held a pull request since the connection was made.</summary>
    public bool WasSeen(string key)
    {
        lock (_queues)
        {
            return _queues.TryGetValue(key, out var known) && known.Seen;
        }
    }

    /// <summary>Forgets the queue named <paramref name="key"/>; it shows again once a pull request joins it.</summary>
    public void Forget(string key)
    {
        lock (_queues)
        {
            _queues.Remove(key);
        }
    }
}
