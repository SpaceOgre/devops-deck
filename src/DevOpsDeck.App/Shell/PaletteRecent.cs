using System.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shell;

/// <summary>One item opened beside, as the palette's Recent lists it.</summary>
/// <param name="Ref">The item.</param>
/// <param name="Title">The row's text: the id and title (<c>!4830 Rotate the search index nightly</c>).</param>
/// <param name="IconKey">The kind's icon (a work item's type icon).</param>
/// <param name="IconColour">The icon's colour, or null.</param>
/// <param name="IsLocal">The app's own item (a help topic): kept across a connection change, as its tab is.</param>
/// <param name="OpenedAt">When it was last opened.</param>
/// <param name="Order">The order it was opened in, for two opened at the same time.</param>
public sealed record RecentItem(ItemRef Ref, string Title, string IconKey, HexColour? IconColour, bool IsLocal, DateTimeOffset OpenedAt, long Order);

/// <summary>
/// The items opened beside lately, newest first, without duplicates and at most <see cref="Max"/>. In memory only: never
/// written to disk or logged, and cleared (but the app's own items) when the connection changes. An item is listed once
/// its tab has read it, with the title the tab read (no request of its own); one that could not be read is not remembered.
/// </summary>
public sealed class PaletteRecent(TimeProvider time)
{
    /// <summary>The most items remembered.</summary>
    public const int Max = 20;

    private readonly List<RecentItem> _items = [];
    private readonly Dictionary<IItemTab, Opening> _open = new(ReferenceEqualityComparer.Instance);
    private long _order;
    private int _generation;

    /// <summary>The items, newest first.</summary>
    public IReadOnlyList<RecentItem> Items => _items;

    /// <summary>
    /// Remembers <paramref name="tab"/>'s item as opened now: at once when it was read, else once it is. A tab opened again
    /// is listened to once still, and the last opening counts for the time and the order.
    /// </summary>
    public void Opened(IItemTab tab, bool isLocal)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!_open.TryGetValue(tab, out var open))
        {
            open = new Opening(this, tab, isLocal);
            _open.Add(tab, open);
            tab.PropertyChanged += open.OnChanged;
        }

        (open.At, open.Order, open.Generation) = (time.GetUtcNow(), ++_order, _generation);
        Take(open);
    }

    /// <summary>The tab closed: no longer listened to. Its item stays.</summary>
    public void Closed(IItemTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_open.Remove(tab, out var open))
        {
            tab.PropertyChanged -= open.OnChanged;
        }
    }

    // Opened before a connection change: an answer that comes after it is the old organisation's.
    private void Take(Opening open)
    {
        if (open.Tab.LoadedAt is not null && (open.IsLocal || (open.Generation == _generation && open.Tab.Connection?.IsRemoved != true)))
        {
            Add(Of(open.Tab, open.IsLocal, open.At, open.Order));
        }
    }

    /// <summary>Forgets every item of the connection (the app's own stay).</summary>
    public void Clear()
    {
        _generation++;
        _items.RemoveAll(i => !i.IsLocal);
    }

    /// <summary>Forgets the items of a project the app no longer works with; one still being read is not added.</summary>
    public void Leave(Func<ItemRef, bool> isGone)
    {
        ArgumentNullException.ThrowIfNull(isGone);
        _items.RemoveAll(i => !i.IsLocal && isGone(i.Ref));
    }

    /// <summary>How long ago, as a Recent row says it: <c>just now</c>, <c>10 min ago</c>, <c>1 h ago</c>, <c>3 d ago</c>.</summary>
    public static string Age(TimeSpan age) => age switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalHours: < 1 } => $"{(int)age.TotalMinutes} min ago",
        { TotalDays: < 1 } => $"{(int)age.TotalHours} h ago",
        _ => $"{(int)age.TotalDays} d ago",
    };

    private static RecentItem Of(IItemTab tab, bool isLocal, DateTimeOffset at, long order)
    {
        var lead = tab.Ref.Kind switch
        {
            "workitem" => $"#{tab.Ref.Id.TrimStart('#')}",
            "pipelinerun" => $"Run {tab.Ref.Id}",
            "pullrequest" => tab.ShortLabel,
            _ => null,
        };
        var title = tab.Title is { Length: > 0 } read ? read : tab.Name;
        return new RecentItem(tab.Ref, lead is null ? title : $"{lead} {title}", tab.IconKey, tab.IconColour, isLocal, at, order);
    }

    private void Add(RecentItem item)
    {
        if (_items.Find(i => i.Ref == item.Ref) is { } earlier)
        {
            if (earlier.Order > item.Order)
            {
                return;
            }

            _items.Remove(earlier);
        }

        var at = _items.FindIndex(i => i.Order < item.Order);
        _items.Insert(at < 0 ? _items.Count : at, item);
        if (_items.Count > Max)
        {
            _items.RemoveRange(Max, _items.Count - Max);
        }
    }

    // One open tab's last opening. It listens also after the read: the tab takes its title in after it says when it was
    // read, and a later read may change it.
    private sealed class Opening(PaletteRecent recent, IItemTab tab, bool isLocal)
    {
        public IItemTab Tab => tab;

        public bool IsLocal => isLocal;

        public DateTimeOffset At { get; set; }

        public long Order { get; set; }

        public int Generation { get; set; }

        public void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(IItemTab.LoadedAt) or nameof(IItemTab.Title) or nameof(IItemTab.IconKey) or nameof(IItemTab.IconColour))
            {
                recent.Take(this);
            }
        }
    }
}
