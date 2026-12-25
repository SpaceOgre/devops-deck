namespace DevOpsDeck.App.Shared.Lists;

/// <summary>
/// The selections of several projects' lists seen as one, for a list that shows all their rows (<c>ListSelection.Rows</c>).
/// Each row stays its own project's, and only one of them has a selection: whoever joins them clears the others and then
/// calls <see cref="Say"/>. Holds no rows of its own.
/// </summary>
public sealed class JoinedSelection : IRowSelection, IDisposable
{
    private IReadOnlyList<IRowSelection> _parts = [];

    /// <inheritdoc />
    public event EventHandler? SelectionChanged;

    /// <inheritdoc />
    public event EventHandler? RowPicked;

    public bool HasSelection => Holder is not null;

    public object? SelectedItem => Holder?.SelectedItem;

    public int Count => _parts.Sum(p => p.Count);

    public int SelectedIndex => Holder is { SelectedIndex: >= 0 and var at } holder ? _parts.TakeWhile(p => !ReferenceEquals(p, holder)).Sum(p => p.Count) + at : -1;

    public bool IsPicked => _parts.Any(p => p.IsPicked);

    public bool HasKept => _parts.Any(p => p.HasKept);

    /// <summary>The first with rows, or null.</summary>
    public IRowSelection? First => _parts.FirstOrDefault(p => p.Count > 0);

    private IRowSelection? Holder => _parts.FirstOrDefault(p => p.HasSelection);

    /// <summary>The selections it is over, first to last as the page shows them.</summary>
    public void Join(IReadOnlyList<IRowSelection> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        foreach (var part in _parts)
        {
            part.RowPicked -= OnPicked;
        }

        _parts = parts;
        foreach (var part in _parts)
        {
            part.RowPicked += OnPicked;
        }
    }

    /// <summary>The selection moved from one of them to another, or within one: says so once.</summary>
    public void Say() => SelectionChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Moves by <paramref name="delta"/> rows across all of them; returns the new row.</summary>
    public object? Move(int delta) => RowSelection.Move(_parts, delta);

    public void SelectAt(int index)
    {
        foreach (var part in _parts)
        {
            if (index < part.Count)
            {
                part.SelectAt(index);
                return;
            }

            index -= part.Count;
        }
    }

    public void Claim() => Holder?.Claim();

    public void SelectFirst() => First?.SelectFirst();

    public void Clear() => Holder?.Clear();

    public void SelectRow(object row) => _parts.FirstOrDefault(p => p.Holds(row))?.SelectRow(row);

    public bool Holds(object row) => _parts.Any(p => p.Holds(row));

    public void Dispose() => Join([]);

    private void OnPicked(object? sender, EventArgs e) => RowPicked?.Invoke(this, e);
}
