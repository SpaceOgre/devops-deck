namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Where the detail pane was left on each pull request looked at: its tab, each tab's scroll offset and the file tree's
/// collapsed folders, by pull request
/// id, for as long as the pane lives (a connection change drops the pane and this with it). Going back to a pull
/// request shows it as it was left; one not looked at yet starts on Overview at the top. Holds the
/// <see cref="Capacity"/> most recently looked at.
/// </summary>
public sealed class PullRequestPaneMemory
{
    /// <summary>How many pull requests are remembered; the least recently looked at goes first.</summary>
    public const int Capacity = 50;

    private readonly Dictionary<int, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _order = [];

    /// <summary>How many pull requests are remembered.</summary>
    public int Count => _entries.Count;

    /// <summary>The tab <paramref name="id"/> was left on, or Overview when it was not looked at (or was forgotten).</summary>
    public PullRequestTab TabOf(int id) => _entries.TryGetValue(id, out var node) ? Touch(node).Tab : PullRequestTab.Overview;

    /// <summary>The scroll offset of <paramref name="tab"/> on <paramref name="id"/>: 0 when not remembered.</summary>
    public double OffsetOf(int id, PullRequestTab tab) =>
        _entries.TryGetValue(id, out var node) && node.Value.Offsets.TryGetValue(tab, out var offset) ? offset : 0;

    /// <summary>Records the tab shown on <paramref name="id"/>.</summary>
    public void SetTab(int id, PullRequestTab tab) => Touched(id).Tab = tab;

    /// <summary>Records where <paramref name="tab"/> of <paramref name="id"/> is scrolled to.</summary>
    public void SetOffset(int id, PullRequestTab tab, double offset) => Touched(id).Offsets[tab] = offset;

    /// <summary>The folders of <paramref name="id"/>'s file tree that are collapsed, or null when its tree was not shown yet.</summary>
    public HashSet<string>? CollapsedOf(int id) => _entries.TryGetValue(id, out var node) ? node.Value.Collapsed : null;

    /// <summary>Records the set of collapsed folders of <paramref name="id"/>'s file tree (the tree changes it in place).</summary>
    public void SetCollapsed(int id, HashSet<string> collapsed) => Touched(id).Collapsed = collapsed;

    /// <summary>Whether <paramref name="id"/>'s long description was opened with "Show all".</summary>
    public bool IsDescriptionOpen(int id) => _entries.TryGetValue(id, out var node) && node.Value.IsDescriptionOpen;

    /// <summary>Records that <paramref name="id"/>'s long description was opened, or folded again.</summary>
    public void SetDescriptionOpen(int id, bool open) => Touched(id).IsDescriptionOpen = open;

    private Entry Touched(int id)
    {
        if (_entries.TryGetValue(id, out var node))
        {
            return Touch(node);
        }

        if (_entries.Count >= Capacity && _order.Last is { } oldest)
        {
            _entries.Remove(oldest.Value.Id);
            _order.RemoveLast();
        }

        node = _order.AddFirst(new Entry(id));
        _entries[id] = node;
        return node.Value;
    }

    private Entry Touch(LinkedListNode<Entry> node)
    {
        if (!ReferenceEquals(_order.First, node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
        }

        return node.Value;
    }

    private sealed class Entry(int id)
    {
        public int Id { get; } = id;

        public PullRequestTab Tab { get; set; } = PullRequestTab.Overview;

        public Dictionary<PullRequestTab, double> Offsets { get; } = [];

        public HashSet<string>? Collapsed { get; set; }

        public bool IsDescriptionOpen { get; set; }
    }
}
