using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Shared.Lists;

/// <summary>
/// A list selection seen without its row type, so a page can chain the selections of two slices (home: pull requests,
/// then work items) and move across them with j/k (<see cref="RowSelection.Move"/>).
/// </summary>
public interface IRowSelection
{
    /// <summary>Raised after the selected row changed (to another row or to none).</summary>
    event EventHandler? SelectionChanged;

    /// <summary>Raised when the user picked a row in a list (<see cref="SelectRow"/>), also the one already selected.</summary>
    event EventHandler? RowPicked;

    bool HasSelection { get; }

    /// <summary>The selected row, for the view to focus its list item; null when none.</summary>
    object? SelectedItem { get; }

    /// <summary>The number of rows the page shows now, in order.</summary>
    int Count { get; }

    /// <summary>The selected row's place among them, or -1.</summary>
    int SelectedIndex { get; }

    /// <summary>Selects the row at <paramref name="index"/> of those the page shows.</summary>
    void SelectAt(int index);

    /// <summary>Whether the selected row is the user's own: picked, moved to or acted on, not one chosen automatically.</summary>
    bool IsPicked { get; }

    /// <summary>The selected row, also one chosen automatically, is the user's own from now on.</summary>
    void Claim();

    /// <summary>Whether the selected row is one its list no longer has: selecting another takes it out of its group at once.</summary>
    bool HasKept { get; }

    /// <summary>Selects the first row as the page's automatic choice, which the first row keeps following.</summary>
    void SelectFirst();

    /// <summary>Selects nothing.</summary>
    void Clear();

    /// <summary>
    /// Selects <paramref name="row"/>, a row the user picked in a list (so it is no longer an automatic choice);
    /// anything that is not a row is ignored.
    /// </summary>
    void SelectRow(object row);

    /// <summary>Whether <paramref name="row"/> is one of the rows shown now.</summary>
    bool Holds(object row);
}

/// <summary>Moves a selection across one list or a chain of them.</summary>
public static class RowSelection
{
    /// <summary>Why a kept row left a list of what waits for me, when that is not known (<see cref="RowSelection{TRow}.GoneReason"/>).</summary>
    public const string NoLongerWaits = "No longer waits for you";

    /// <summary>The same for a list of anything else.</summary>
    public const string NoLongerListed = "No longer in this list";

    /// <summary>
    /// Moves the selection by <paramref name="delta"/> rows across <paramref name="chain"/> (first to last, as the
    /// page shows them): from nothing selected, down starts at the first row and up at the last; it stops at either
    /// end. The selection that gets the row is set; the others are cleared. Returns the new row, or null without rows.
    /// </summary>
    public static object? Move(IReadOnlyList<IRowSelection> chain, int delta)
    {
        ArgumentNullException.ThrowIfNull(chain);
        var total = chain.Sum(s => s.Count);
        if (total == 0)
        {
            return null;
        }

        var current = -1;
        var offset = 0;
        foreach (var selection in chain)
        {
            if (selection.SelectedIndex >= 0)
            {
                current = offset + selection.SelectedIndex;
                break;
            }

            offset += selection.Count;
        }

        var next = current < 0 ? (delta >= 0 ? 0 : total - 1) : Math.Clamp(current + delta, 0, total - 1);
        offset = 0;
        IRowSelection? target = null;
        foreach (var selection in chain)
        {
            if (target is null && next < offset + selection.Count)
            {
                target = selection;
                selection.SelectAt(next - offset);
            }

            offset += selection.Count;
        }

        foreach (var selection in chain)
        {
            if (!ReferenceEquals(selection, target))
            {
                selection.Clear();
            }
        }

        return target?.SelectedItem;
    }
}

/// <summary>
/// The selected row of a page's lists: every list on the page binds its selection to <see cref="Selected"/>. It moves
/// with j/k (<see cref="Move"/>), keeps a sensible row when the lists change (<see cref="Keep"/>: with
/// <see cref="AutoSelect"/> the first row until the user picks one), and tells the detail pane when the selected row's
/// data changed (<see cref="SelectedRowChanged"/>, after a refresh replaced its snapshot). Holds no Avalonia types.
/// <para>
/// What the user reads stays until they choose something else: a row of their own that a refresh took out of every group
/// stays selected and in its place, as the one <see cref="Kept"/> row. A page's refresh is <see cref="Arrange"/>, then
/// <see cref="Fill"/> (or <see cref="WithKept"/>) per group, then <see cref="Keep"/>.
/// </para>
/// </summary>
/// <typeparam name="TRow">The row view model.</typeparam>
public sealed partial class RowSelection<TRow> : ObservableObject, IRowSelection, IDisposable
    where TRow : class, INotifyPropertyChanged
{
    private readonly Func<IReadOnlyList<TRow>> _rows;
    private readonly Func<TRow, object>? _key;

    // The row selected by Keep; while it is still selected, the first row keeps being chosen (lists may arrive one
    // after the other, so another row may be first for a moment).
    private TRow? _autoSelected;
    private TRow? _watched;

    private ObservableCollection<TRow>? _keptIn;
    private object? _seenRead;

    // How a kept row is read (ReadKeptWith), and whether the one kept now was.
    private AppVisibility? _visibility;
    private Func<object?>? _listRead;
    private Func<TRow, CancellationToken, Task<Func<string?>>>? _readKept;
    private Func<TRow, bool>? _isFinal;
    private bool _wasRead;

    /// <param name="rows">The rows in the order the page shows them.</param>
    /// <param name="key">
    /// A row's identity (a pull request's or work item's id): when a refresh re-creates the selected row (it moved to
    /// another group), <see cref="Keep"/> selects the new row with the same key instead of letting the selection go.
    /// </param>
    public RowSelection(Func<IReadOnlyList<TRow>> rows, Func<TRow, object>? key = null)
    {
        _rows = rows ?? throw new ArgumentNullException(nameof(rows));
        _key = key;
    }

    /// <inheritdoc />
    public event EventHandler? SelectionChanged;

    /// <inheritdoc />
    public event EventHandler? RowPicked;

    /// <summary>Raised when a property of the selected row changes (a refresh replaced its data).</summary>
    public event EventHandler<PropertyChangedEventArgs>? SelectedRowChanged;

    /// <summary>Raised after the kept row was taken out of its group because the user left it.</summary>
    public event EventHandler? KeptLeft;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial TRow? Selected { get; set; }

    /// <summary>
    /// The selected row when its list no longer has it: still in its old group (never counted, <see cref="RowGroup{TRow}.Listed"/>)
    /// with a reason (<see cref="FetchedRow.KeptReason"/>), until another row is selected, the page is left or its list has it
    /// again. At most one, always the selected one.
    /// </summary>
    public TRow? Kept { get; private set; }

    /// <summary>The read of the kept row (<see cref="ReadKeptWith"/>).</summary>
    public SelectionLoad KeptRead { get; } = new();

    /// <summary>Whether the page is shown. Leaving it lets the kept row go; nothing is kept while it is hidden.</summary>
    public bool IsShown
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            if (value && Selected is null)
            {
                Keep();
            }
            else if (!value && Kept is not null)
            {
                Clear();
            }
        }
    } = true;

    public bool IsPicked => Selected is not null && !ReferenceEquals(Selected, _autoSelected);

    public bool HasSelection => Selected is not null;

    public bool HasKept => Kept is not null;

    /// <summary>
    /// Whether the first row is selected by itself (and again when the selected row goes). A page that keeps one
    /// selection across several lists (home) turns it off: then a row that left only clears the selection.
    /// </summary>
    public bool AutoSelect
    {
        get;
        set
        {
            field = value;
            Keep();
        }
    } = true;

    object? IRowSelection.SelectedItem => Selected;

    int IRowSelection.Count => _rows().Count;

    int IRowSelection.SelectedIndex => Selected is { } selected ? IndexOf(_rows(), selected) : -1;

    /// <summary>The rows in the order the page shows them.</summary>
    public IReadOnlyList<TRow> Rows() => _rows();

    /// <summary>
    /// How a kept row is read by its id, as its list no longer brings it: once for each new read of the list, not while the
    /// window is minimised or in the tray, and no more once what was read is final.
    /// </summary>
    /// <param name="visibility">Whether the window can be seen.</param>
    /// <param name="listRead">The list's latest read (its source's value): another object after each read, the same while a list is only shown again.</param>
    /// <param name="read">Reads the row. What it returns shows the answer and gives the reason the row left; null when that is not known.</param>
    /// <param name="isFinal">Whether the row as read cannot change any more (completed, answered, finished); null: it always can.</param>
    public void ReadKeptWith(
        AppVisibility visibility, Func<object?> listRead, Func<TRow, CancellationToken, Task<Func<string?>>> read, Func<TRow, bool>? isFinal = null)
    {
        _visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));
        _listRead = listRead ?? throw new ArgumentNullException(nameof(listRead));
        _readKept = read ?? throw new ArgumentNullException(nameof(read));
        _isFinal = isFinal;
    }

    /// <summary>Moves the selection by <paramref name="delta"/> rows; returns the new row, or null without rows.</summary>
    public TRow? Move(int delta) => (TRow?)RowSelection.Move([this], delta);

    /// <summary>
    /// The user acted on the selected row: it is theirs from now on, also when it was chosen automatically, and a kept one
    /// is read again, final or not.
    /// </summary>
    public void Claim()
    {
        _autoSelected = null;
        _wasRead = false;
    }

    /// <summary>
    /// Before the groups are filled again: decides whether the selected row, when none of the new rows (<paramref name="keys"/>)
    /// is it, is kept. After a filter or view the user changed (<paramref name="refreshed"/> false) it never is.
    /// </summary>
    public void Arrange(IEnumerable<object> keys, bool refreshed)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (Selected is not { } selected || _key is null)
        {
            return;
        }

        if (!refreshed || !IsShown || keys.Contains(_key(selected)))
        {
            // Back in its list, or replaced: the groups' new rows say which, so nothing is removed here.
            Release();
        }
        else if (IsPicked)
        {
            Kept = selected;
            SetReason(selected, (selected as FetchedRow)?.KeptReason ?? GoneReason);
        }
    }

    /// <summary>Brings <paramref name="group"/> in line with <paramref name="rows"/>, in place, with the kept row where it was.</summary>
    public void Fill(RowGroup<TRow> group, IReadOnlyList<TRow> rows)
    {
        ArgumentNullException.ThrowIfNull(group);
        KeyedListDiffer.Apply(group, WithKept(group, rows), Key);
        group.Keeps(ReferenceEquals(_keptIn, group) ? Kept : null);
    }

    /// <summary>
    /// <paramref name="rows"/> with the kept row when <paramref name="group"/> holds it: after the nearest row above it that
    /// is still there, so it never leaves the collection (its list item and the keyboard focus stay).
    /// </summary>
    public IReadOnlyList<TRow> WithKept(ObservableCollection<TRow> group, IReadOnlyList<TRow> rows)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(rows);
        if (Kept is not { } kept || group.IndexOf(kept) is not (>= 0 and var at))
        {
            return rows;
        }

        _keptIn = group;
        (group as RowGroup<TRow>)?.Keeps(kept);
        var places = rows.Select((row, index) => (Key: Key(row), index)).ToDictionary(r => r.Key, r => r.index);
        var place = 0;
        for (var above = at - 1; above >= 0; above--)
        {
            if (places.TryGetValue(Key(group[above]), out var found))
            {
                place = found + 1;
                break;
            }
        }

        return [.. rows.Take(place), kept, .. rows.Skip(place)];
    }

    /// <summary>
    /// After the rows changed (call it once a whole refresh is applied, not on each collection change): a selected row
    /// that was re-created with the same key (it moved to another group) stays selected as its new row. With
    /// <see cref="AutoSelect"/>, the first row is selected until the user picks one, and a selected row that left
    /// (completed, or its group closed) is replaced by the first. Without it, such a row only clears the selection.
    /// </summary>
    public void Keep()
    {
        ShowKept();
        var rows = _rows();
        var selected = Selected;
        if (selected is not null && _key is not null && IndexOf(rows, selected) < 0
            && rows.FirstOrDefault(r => Equals(_key(r), _key(selected))) is { } same)
        {
            if (ReferenceEquals(selected, _autoSelected))
            {
                _autoSelected = same;
            }

            Selected = selected = same;
        }

        if (!AutoSelect)
        {
            if (selected is not null && IndexOf(rows, selected) < 0)
            {
                Selected = null;
            }

            return;
        }

        if (selected is null || ReferenceEquals(selected, _autoSelected) || IndexOf(rows, selected) < 0)
        {
            _autoSelected = rows.Count > 0 ? rows[0] : null;
            Selected = _autoSelected;
        }
    }

    void IRowSelection.SelectAt(int index)
    {
        var row = _rows()[index];
        _autoSelected = null;
        Selected = row;
    }

    void IRowSelection.SelectFirst() => Selected = _autoSelected = _rows() is [var first, ..] ? first : null;

    /// <inheritdoc />
    public void Clear() => Selected = null;

    /// <inheritdoc />
    public void SelectRow(object row)
    {
        if (row is TRow selected)
        {
            // A row the user picked is theirs, also when it is the one chosen automatically.
            _autoSelected = null;
            Selected = selected;
            RowPicked?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public bool Holds(object row) => row is TRow shown && IndexOf(_rows(), shown) >= 0;

    public void Dispose()
    {
        KeptRead.Dispose();
        Watch(null);
    }

    // The kept row's read: one for each new read of its list.
    private void ShowKept()
    {
        var read = _listRead?.Invoke();
        if (Kept is not { } kept)
        {
            _seenRead = read;
            return;
        }

        if (_keptIn is null)
        {
            // No group showed it (a closed one had it): there is no place to keep it in.
            Release();
            return;
        }

        // Not marked as seen while the window is hidden: the first refresh after it is back reads.
        if (ReferenceEquals(read, _seenRead) || _readKept is not { } readKept || _visibility is not { IsWindowVisible: true })
        {
            return;
        }

        _seenRead = read;
        if (_wasRead && _isFinal?.Invoke(kept) == true)
        {
            return;
        }

        KeptRead.StartQuiet(
            ct => readKept(kept, ct),
            show =>
            {
                SetReason(kept, show() ?? GoneReason);
                _wasRead = true;
            },
            "Could not read it again");
    }

    /// <summary>A kept row's reason when it is not known, on a list of what waits for me; another list says what it is.</summary>
    public string GoneReason { get; set; } = RowSelection.NoLongerWaits;

    private void SetReason(TRow row, string? reason)
    {
        (row as FetchedRow)?.KeptReason = reason;
        (_keptIn as RowGroup<TRow>)?.Keeps(reason is null ? null : row);
    }

    // The row is an ordinary one again: whoever fills or empties its group decides where it goes.
    private ObservableCollection<TRow>? Release()
    {
        var group = _keptIn;
        if (Kept is { } kept)
        {
            KeptRead.Stop();
            Kept = null;
            _wasRead = false;
            SetReason(kept, null);
            _keptIn = null;
        }

        return group;
    }

    private object Key(TRow row) => _key?.Invoke(row) ?? row;

    partial void OnSelectedChanged(TRow? value)
    {
        if (!ReferenceEquals(value, _autoSelected))
        {
            _autoSelected = null;
        }

        if (Kept is { } kept && !ReferenceEquals(kept, value) && Release() is { } group)
        {
            _ = group.Remove(kept);
            (group as RowGroup<TRow>)?.Keeps(null);
            KeptLeft?.Invoke(this, EventArgs.Empty);
        }

        Watch(value);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Watch(TRow? row)
    {
        _watched?.PropertyChanged -= OnRowChanged;
        _watched = row;
        _watched?.PropertyChanged += OnRowChanged;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e) => SelectedRowChanged?.Invoke(this, e);

    private static int IndexOf(IReadOnlyList<TRow> rows, TRow row)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (ReferenceEquals(rows[i], row))
            {
                return i;
            }
        }

        return -1;
    }
}
