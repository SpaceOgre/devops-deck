using System.ComponentModel;

namespace DevOpsDeck.App.Shared.Lists;

/// <summary>
/// One group of rows as a page shows it, filled through its page's selection (<see cref="RowSelection{TRow}.Fill"/>), which
/// may leave a row in it that its list no longer has (<see cref="RowSelection{TRow}.Kept"/>). Headings show
/// <see cref="Listed"/>, never <c>Count</c>.
/// </summary>
/// <typeparam name="TRow">The row view model.</typeparam>
public sealed class RowGroup<TRow> : ObservableRowList<TRow>
    where TRow : class
{
    private TRow? _kept;

    /// <summary>
    /// The rows the list has: this group's own kept row is not counted. Another page may show the same row as an ordinary
    /// one, which is why the row itself (<see cref="FetchedRow.IsKept"/>) is not asked.
    /// </summary>
    public int Listed => _kept is { } kept && Contains(kept) ? Count - 1 : Count;

    /// <summary>Which of the rows is only kept (null: none), and tells the heading to count again.</summary>
    internal void Keeps(TRow? kept)
    {
        _kept = kept;
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Listed)));
    }
}
