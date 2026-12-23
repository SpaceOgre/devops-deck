using System.Diagnostics.CodeAnalysis;

namespace DevOpsDeck.App.Shared.Lists;

/// <summary>
/// The rows a panel keeps by key across refreshes, whether they are shown now or filtered out, so a row that comes back is
/// the one that was there.
/// </summary>
public sealed class RowCache<TKey, TRow>(IEqualityComparer<TKey>? comparer = null)
    where TKey : notnull
{
    private readonly Dictionary<TKey, TRow> _rows = new(comparer);

    public int Count => _rows.Count;

    /// <summary>The row kept for <paramref name="key"/>; there must be one.</summary>
    public TRow this[TKey key] => _rows[key];

    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TRow row) => _rows.TryGetValue(key, out row);

    /// <summary>The row of <paramref name="key"/>, made (not updated) when there is none.</summary>
    public TRow Get(TKey key, Func<TKey, TRow> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        if (!_rows.TryGetValue(key, out var row))
        {
            _rows[key] = row = make(key);
        }

        return row;
    }

    /// <summary>Drops the rows of every key not in <paramref name="listed"/>.</summary>
    public void Keep(IEnumerable<TKey> listed)
    {
        var kept = listed.ToHashSet(_rows.Comparer);
        foreach (var gone in _rows.Keys.Where(key => !kept.Contains(key)).ToList())
        {
            _rows.Remove(gone);
        }
    }
}
