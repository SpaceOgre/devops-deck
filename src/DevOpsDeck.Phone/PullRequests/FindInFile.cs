using System.Globalization;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.TextFind;

namespace DevOpsDeck.Phone.PullRequests;

/// <summary>The places of a line that are found: which characters, and which of them is the current one (-1: none).</summary>
public sealed record FoundInLine(IReadOnlyList<CharRange> Places, int Current)
{
    public bool Equals(FoundInLine? other) => other is not null && Current == other.Current && Places.SequenceEqual(other.Places);

    public override int GetHashCode() => HashCode.Combine(Current, Places.Count);
}

/// <summary>A line of a file as it is shown: the same number may be a removed line and an added one.</summary>
public readonly record struct LineKey(string Number, LineChange Change);

/// <summary>
/// Find in a file, the same in a pull request's file and in one of a repository: every place of a text, ignoring case, and
/// the one that is looked at. The text is in memory only.
/// </summary>
public sealed class FindInFile
{
    private IReadOnlyList<FileRow> _rows = [];
    private List<(LineKey Line, CharRange Place)> _places = [];

    public event Action? Changed;

    public string Text { get; private set; } = string.Empty;

    /// <summary>The box is on the screen. A word that a search found is marked without it.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Which place is looked at, from 0, or -1.</summary>
    public int Current { get; private set; } = -1;

    /// <summary><c>3 of 12</c>, or that there are none.</summary>
    public string Count => TextSearch.CountText(Current, _places.Count, Text.Length > 0);

    public bool CanMove => _places.Count > (Current < 0 ? 0 : 1);

    /// <summary>The found places by their line.</summary>
    public IReadOnlyDictionary<LineKey, FoundInLine> Lines { get; private set; } = new Dictionary<LineKey, FoundInLine>();

    /// <summary>The line to bring on the screen; the screen does so whenever <see cref="Moves"/> is another number.</summary>
    public LineKey? Target { get; private set; }

    /// <summary>Where in <see cref="Target"/>, or null: the line itself.</summary>
    public CharRange? TargetPlace => Current >= 0 ? _places[Current].Place : null;

    public int Moves { get; private set; }

    public void Open()
    {
        IsOpen = true;
        Changed?.Invoke();
    }

    /// <summary>Closes the box; nothing is marked any more.</summary>
    public void Close()
    {
        IsOpen = false;
        Text = string.Empty;
        LookAgain(null);
        Changed?.Invoke();
    }

    public void Type(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text != Text)
        {
            Text = text;
            LookAgain(null);
            Go();
        }
    }

    /// <summary>The next place (1) or the one before (-1), round.</summary>
    public void Move(int step)
    {
        if (_places.Count > 0)
        {
            Current = Current < 0 && step < 0 ? _places.Count - 1 : (Current + step + _places.Count) % _places.Count;
            Mark();
            Go();
        }
    }

    /// <summary>
    /// Marks <paramref name="word"/>, without the box, beginning at <paramref name="line"/>. Where the word is not among the
    /// characters that are shown of that line, the line itself is gone to, and no place is the current one.
    /// </summary>
    internal void Begin(string word, int line)
    {
        var wanted = new LineKey(line.ToString(CultureInfo.InvariantCulture), LineChange.None);
        Text = word;
        LookAgain(wanted);
        if (Current >= 0 && _places[Current].Line == wanted)
        {
            Go();
            return;
        }

        Current = -1;
        Mark();
        GoTo(line);
    }

    internal void GoTo(int line)
    {
        Target = new LineKey(line.ToString(CultureInfo.InvariantCulture), LineChange.None);
        Moves++;
        Changed?.Invoke();
    }

    /// <summary>The file's rows are others now; the place that was looked at stays, when it is still there.</summary>
    internal void Look(IReadOnlyList<FileRow> rows)
    {
        if (!ReferenceEquals(rows, _rows))
        {
            _rows = rows;
            LookAgain(Current >= 0 ? _places[Current].Line : null);
        }
    }

    private void LookAgain(LineKey? from)
    {
        var before = Current >= 0 ? _places[Current] : default;
        _places = [];
        if (Text.Length > 0)
        {
            var inLine = new List<CharRange>();
            foreach (var row in _rows.OfType<CodeRow>())
            {
                inLine.Clear();
                TextSearch.FindIn(row.Text, Text, matchCase: false, inLine, TextSearch.MaxMatches - _places.Count);
                _places.AddRange(inLine.Select(p => (new LineKey(row.Number, row.Change), p)));
                if (_places.Count >= TextSearch.MaxMatches)
                {
                    break;
                }
            }
        }

        Current = _places.Count == 0 ? -1
            : from is null ? 0
            : _places.IndexOf(before) is >= 0 and var same ? same
            : Math.Max(0, _places.FindIndex(p => p.Line == from));
        Mark();
    }

    private void Mark()
    {
        var lines = new Dictionary<LineKey, FoundInLine>();
        var index = 0;
        foreach (var group in _places.GroupBy(p => p.Line))
        {
            var places = group.Select(p => p.Place).ToList();
            lines[group.Key] = new FoundInLine(places, Current >= index && Current < index + places.Count ? Current - index : -1);
            index += places.Count;
        }

        Lines = lines;
    }

    private void Go()
    {
        if (Current >= 0)
        {
            Target = _places[Current].Line;
            Moves++;
        }

        Changed?.Invoke();
    }
}
