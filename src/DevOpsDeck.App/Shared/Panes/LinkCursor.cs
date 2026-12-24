using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>
/// A detail pane's link cursor: the links of what it shows, in order, and the one under the cursor (none at first).
/// j/k in the focused detail pane move it, Enter opens the link under it. A new list of links (another selection, a
/// reload) puts the cursor on none again. Holds no Avalonia types.
/// </summary>
/// <param name="open">Opens a link (Enter, a click).</param>
/// <param name="openInBrowser">Opens a link in the browser (Shift+Enter); null: as <paramref name="open"/>.</param>
public sealed partial class LinkCursor(Func<object, Task> open, Func<object, Task>? openInBrowser = null) : ObservableObject, IPaneLinks
{
    private readonly Func<object, Task> _open = open ?? throw new ArgumentNullException(nameof(open));
    private readonly Func<object, Task> _openInBrowser = openInBrowser ?? open;

    /// <summary>The links, as the view lists them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Count), nameof(HasItems))]
    public partial IReadOnlyList<CursorItem> Items { get; private set; } = [];

    /// <summary>The link under the cursor, or null.</summary>
    [ObservableProperty]
    public partial CursorItem? Current { get; private set; }

    public int Count => Items.Count;

    /// <inheritdoc />
    public string Noun { get; init; } = "link";

    /// <summary>There is at least one link (a view shows the links' section only then).</summary>
    public bool HasItems => Items.Count > 0;

    /// <summary>
    /// Left (-1) or Right (+1) on the link under the cursor, for links that are a tree (the run pane's coverage folders):
    /// given the link's value and the direction, true when it handled the key. Null: the keys are left to the focused
    /// control, as for any list of links.
    /// </summary>
    public Func<object, int, bool>? FoldLink { get; init; }

    bool IPaneLinks.Fold(int direction) => Current is { } current && FoldLink?.Invoke(current.Value, direction) == true;

    /// <summary>
    /// Shows <paramref name="values"/> as the links. With <paramref name="keep"/> (a reload of the same selection) the
    /// cursor stays on the link that <paramref name="sameLink"/> finds among them; else it goes back to none. A value that is
    /// the very object shown before keeps its item, so <see cref="Current"/> changes only when the cursor goes to another link.
    /// </summary>
    public void Reset(IEnumerable<object> values, bool keep = false, Func<object, object, bool>? sameLink = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        var before = Current;
        var previous = keep ? before?.Value : null;
        var shown = new Dictionary<object, CursorItem>(ReferenceEqualityComparer.Instance);
        foreach (var item in keep ? Items : [])
        {
            shown[item.Value] = item;
        }

        Items = [.. values.Select(v => shown.Remove(v, out var item) ? item : new CursorItem(v))];
        var current = previous is null ? null : Items.FirstOrDefault(i => (sameLink ?? Equals)(i.Value, previous));
        if (before != current)
        {
            before?.IsCursor = false;
        }

        Current = current;
        current?.IsCursor = true;
    }

    public bool Move(int delta)
    {
        if (Items.Count == 0)
        {
            return false;
        }

        var index = Current is null ? -1 : IndexOf(Current);
        var next = index < 0 ? (delta >= 0 ? 0 : Items.Count - 1) : Math.Clamp(index + delta, 0, Items.Count - 1);
        Current?.IsCursor = false;
        Current = Items[next];
        Current.IsCursor = true;
        return true;
    }

    public bool OpenCurrent()
    {
        if (Current is not { } current)
        {
            return false;
        }

        _ = _open(current.Value);
        return true;
    }

    public bool OpenCurrentInBrowser()
    {
        if (Current is not { } current)
        {
            return false;
        }

        _ = _openInBrowser(current.Value);
        return true;
    }

    /// <summary>Puts the cursor on the link whose value is <paramref name="value"/>, without opening it; false when none is.</summary>
    public bool MoveTo(object value)
    {
        if (Items.FirstOrDefault(i => Equals(i.Value, value)) is not { } item)
        {
            return false;
        }

        Current?.IsCursor = false;
        Current = item;
        item.IsCursor = true;
        return true;
    }

    /// <summary>Puts the cursor on <paramref name="item"/> (a click on it) and opens it.</summary>
    public Task OpenAsync(CursorItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Current?.IsCursor = false;
        Current = item;
        item.IsCursor = true;
        return _open(item.Value);
    }

    /// <summary>Puts the cursor on <paramref name="item"/> (a Ctrl+click on it) and opens it in the browser.</summary>
    public Task OpenInBrowserAsync(CursorItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Current?.IsCursor = false;
        Current = item;
        item.IsCursor = true;
        return _openInBrowser(item.Value);
    }

    /// <summary>What a click on <paramref name="item"/> does: opens it beside, or in the browser with Ctrl.</summary>
    public Task ClickAsync(CursorItem item, bool inBrowser) => inBrowser ? OpenInBrowserAsync(item) : OpenAsync(item);

    private int IndexOf(CursorItem item)
    {
        for (var i = 0; i < Items.Count; i++)
        {
            if (ReferenceEquals(Items[i], item))
            {
                return i;
            }
        }

        return -1;
    }
}
