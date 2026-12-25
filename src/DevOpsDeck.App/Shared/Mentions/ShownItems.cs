using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>
/// The work items and pull requests a pane showed lately on this connection, for what a comment suggests after the lists.
/// In memory only, the latest first; only the UI thread uses it.
/// </summary>
public sealed class ShownItems
{
    /// <summary>The most remembered of each kind.</summary>
    public const int Max = 20;

    private readonly Dictionary<MentionKind, List<MentionItem>> _items = [];

    public static ShownItems For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Memory.Get(() => new ShownItems());
    }

    public IReadOnlyList<MentionItem> Of(MentionKind kind) => _items.TryGetValue(kind, out var items) ? items : [];

    /// <summary>A pane shows <paramref name="item"/> now, as it is written here.</summary>
    public void Show(MentionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Forget(item.Shown.Kind, item.Shown.Id);
        if (!_items.TryGetValue(item.Shown.Kind, out var items))
        {
            _items[item.Shown.Kind] = items = [];
        }

        items.Insert(0, item);
        if (items.Count > Max)
        {
            items.RemoveAt(Max);
        }
    }

    /// <summary>It is none to suggest any more (a pull request was completed).</summary>
    public void Forget(MentionKind kind, int id)
    {
        if (_items.TryGetValue(kind, out var items))
        {
            items.RemoveAll(i => i.Shown.Id == id);
        }
    }
}
