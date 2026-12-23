using System.Collections.ObjectModel;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// Brings an <see cref="ObservableCollection{T}"/> in line with a new list by key, in place: removes what went,
/// moves what moved, inserts what is new and updates what stayed. It never resets the collection, so a list
/// keeps its selection and scroll position across refreshes.
/// </summary>
public static class KeyedListDiffer
{
    /// <summary>
    /// Updates <paramref name="target"/> (row view models) from <paramref name="source"/> (fresh data):
    /// <paramref name="create"/> makes a row for a new key, <paramref name="update"/> refreshes an existing row.
    /// </summary>
    public static void Apply<TItem, TSource, TKey>(
        ObservableCollection<TItem> target,
        IReadOnlyList<TSource> source,
        Func<TItem, TKey> itemKey,
        Func<TSource, TKey> sourceKey,
        Func<TSource, TItem> create,
        Action<TItem, TSource> update)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(itemKey);
        ArgumentNullException.ThrowIfNull(sourceKey);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(update);

        var wanted = new HashSet<TKey>();
        foreach (var item in source)
        {
            if (!wanted.Add(sourceKey(item)))
            {
                throw new ArgumentException($"The key '{sourceKey(item)}' occurs more than once.", nameof(source));
            }
        }

        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(itemKey(target[i])))
            {
                target.RemoveAt(i);
            }
        }

        var comparer = EqualityComparer<TKey>.Default;
        for (var i = 0; i < source.Count; i++)
        {
            var key = sourceKey(source[i]);
            if (i < target.Count && comparer.Equals(itemKey(target[i]), key))
            {
                update(target[i], source[i]);
                continue;
            }

            var existing = IndexOf(target, itemKey, key, i + 1);
            if (existing >= 0)
            {
                target.Move(existing, i);
                update(target[i], source[i]);
            }
            else
            {
                target.Insert(i, create(source[i]));
            }
        }
    }

    /// <summary>
    /// Updates <paramref name="target"/> as <c>Apply</c> does, for rows that are shown by the same <paramref name="update"/>
    /// whether they are new or stay: <paramref name="make"/> only makes the row of a new key, and it is updated before it is
    /// put in, so a view never sees an empty row.
    /// </summary>
    public static void ApplyRows<TItem, TSource, TKey>(
        ObservableCollection<TItem> target,
        IReadOnlyList<TSource> source,
        Func<TItem, TKey> itemKey,
        Func<TSource, TKey> sourceKey,
        Func<TKey, TItem> make,
        Action<TItem, TSource> update)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(make);
        Apply(
            target,
            source,
            itemKey,
            sourceKey,
            item =>
            {
                var row = make(sourceKey(item));
                update(row, item);
                return row;
            },
            update);
    }

    /// <summary>
    /// Updates <paramref name="target"/> from <paramref name="source"/> when both hold the same immutable items:
    /// an item whose key stayed but whose value changed is replaced in its slot.
    /// </summary>
    public static void Apply<T, TKey>(ObservableCollection<T> target, IReadOnlyList<T> source, Func<T, TKey> key, IEqualityComparer<T>? comparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(target);
        var equality = comparer ?? EqualityComparer<T>.Default;
        Apply(
            target,
            source,
            key,
            key,
            item => item,
            (existing, incoming) =>
            {
                if (!equality.Equals(existing, incoming))
                {
                    target[target.IndexOf(existing)] = incoming;
                }
            });
    }

    private static int IndexOf<TItem, TKey>(ObservableCollection<TItem> target, Func<TItem, TKey> itemKey, TKey key, int start)
    {
        var comparer = EqualityComparer<TKey>.Default;
        for (var i = start; i < target.Count; i++)
        {
            if (comparer.Equals(itemKey(target[i]), key))
            {
                return i;
            }
        }

        return -1;
    }
}
