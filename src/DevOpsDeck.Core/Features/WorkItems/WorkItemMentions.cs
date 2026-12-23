using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// What the selected work item's texts (its fields and comments) can mention, for <c>MarkdownView</c>: the work items
/// <c>#123</c> names (its children and parent, what a running list holds, and the rest read in one batch) and the people
/// <c>@&lt;GUID&gt;</c> names (<see cref="Shared.People.MentionedPeople"/>). A pull request mention (<c>!123</c>) stays
/// text: the Work items slice reads no pull requests. One per detail pane, filled for the selected item.
/// </summary>
public sealed class WorkItemMentions : IMarkdownMentions
{
    private Dictionary<int, LinkedWorkItem> _workItems = [];
    private Dictionary<Guid, MarkdownPerson> _people = [];

    public WorkItemMentions() => PeopleOnly = new PeopleView(this);

    public event EventHandler? Changed;

    /// <summary>The same people and no work items: what the comment dialog's preview shows.</summary>
    public IMarkdownMentions PeopleOnly { get; }

    public MarkdownMention? Find(MentionKind kind, int id) =>
        kind == MentionKind.WorkItem && _workItems.TryGetValue(id, out var item) ? ToMention(item) : null;

    public MarkdownPerson? FindPerson(Guid id) => _people.GetValueOrDefault(id);

    /// <summary>The work item behind a work item mention, or null.</summary>
    public LinkedWorkItem? WorkItem(int id) => _workItems.GetValueOrDefault(id);

    /// <summary>The ids of the work items known now.</summary>
    public IReadOnlyCollection<int> KnownWorkItems => _workItems.Keys;

    /// <summary>Shows what is known now; raises <see cref="Changed"/> when it differs from before.</summary>
    public void Show(IEnumerable<LinkedWorkItem> workItems, IEnumerable<MarkdownPerson> people)
    {
        var items = workItems.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var known = people.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        if (Same(items, _workItems) && Same(known, _people))
        {
            return;
        }

        _workItems = items;
        _people = known;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A work item's chip: its type's icon in the type's colour, id, title and state.</summary>
    public static MarkdownMention ToMention(LinkedWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new MarkdownMention(MentionKind.WorkItem, item.Id, item.Title, item.IconKey, item.TypeColour, item.State, item.StateColour, item.StateStatus);
    }

    /// <summary>The work items and people mentioned in <paramref name="markdown"/> texts, each once, in order.</summary>
    public static (IReadOnlyList<int> WorkItems, IReadOnlyList<Guid> People) Ids(IEnumerable<string> markdown)
    {
        var texts = markdown.ToList();
        return (
            [.. texts.SelectMany(MarkdownMentions.Find).Where(m => m.Kind == MentionKind.WorkItem).Select(m => m.Id).Distinct()],
            [.. texts.SelectMany(MarkdownMentions.FindPeople).Distinct()]);
    }

    private static bool Same<TKey, T>(Dictionary<TKey, T> a, Dictionary<TKey, T> b)
        where TKey : notnull =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && Equals(pair.Value, other));

    private sealed class PeopleView(WorkItemMentions owner) : IMarkdownMentions
    {
        public event EventHandler? Changed
        {
            add => owner.Changed += value;
            remove => owner.Changed -= value;
        }

        public MarkdownMention? Find(MentionKind kind, int id) => null;

        public MarkdownPerson? FindPerson(Guid id) => owner.FindPerson(id);
    }
}
