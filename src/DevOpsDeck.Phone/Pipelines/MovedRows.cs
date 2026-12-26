namespace DevOpsDeck.Phone.Pipelines;

/// <summary>
/// The rows of a list that a tap changes: for a short moment after they move, a tap is not meant for what is under the finger
/// now.
/// </summary>
public sealed class MovedRows(TimeProvider time)
{
    /// <summary>Longer than the time between the two taps of a double tap.</summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);

    private IReadOnlyList<string>? _rows;
    private long? _movedAt;

    /// <summary>Whether the rows have stood where they are long enough to be tapped.</summary>
    public bool AreStill => _movedAt is not { } at || time.GetElapsedTime(at) >= Settle;

    /// <summary>The rows as they are drawn now, from the top; the first ones drawn have not moved.</summary>
    public void Drawn(IReadOnlyList<string> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (_rows is not null && !_rows.SequenceEqual(rows, StringComparer.Ordinal))
        {
            _movedAt = time.GetTimestamp();
        }

        _rows = rows;
    }
}
