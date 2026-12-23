using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace DevOpsDeck.App.Shared.Lists;

/// <summary>Publishes a contiguous group of rows as one collection change.</summary>
public class ObservableRowList<T> : ObservableCollection<T>
{
    public ObservableRowList()
    {
    }

    public ObservableRowList(IEnumerable<T> rows)
        : base(rows)
    {
    }

    public void InsertRange(int index, IReadOnlyList<T> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            return;
        }

        CheckReentrancy();
        var added = rows.ToList();
        ((List<T>)Items).InsertRange(index, added);
        Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, (IList)added, index));
    }

    public void RemoveRange(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        CheckReentrancy();
        var items = (List<T>)Items;
        var removed = items.GetRange(index, count);
        items.RemoveRange(index, count);
        Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, index));
    }

    public void ReplaceAll(IReadOnlyList<T> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        CheckReentrancy();
        var items = (List<T>)Items;
        items.Clear();
        items.AddRange(rows);
        Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    private void Raise(NotifyCollectionChangedEventArgs change)
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(change);
    }
}
