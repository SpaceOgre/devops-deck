using DevOpsDeck.App.Shared.Design.TextFind;

namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>A place a word or a search was found: the side, the line (0-based) and its characters.</summary>
public readonly record struct DiffMatch(DiffSide Side, int Line, int Start, int Length)
{
    /// <summary>The line as a layout finds it (1-based).</summary>
    public DiffPosition Position => new(Side, Line + 1);
}

/// <summary>
/// Where a word (<see cref="OfWord"/>, the matching word) or a text (<see cref="OfText"/>, the find box) appears in a
/// diff: every line of both sides, also those in collapsed regions, in the order the whole file shows them in the mode
/// (unified: a change's removed lines before its added ones; side by side: row by row, left before right). An unchanged
/// line is one place (its new side) for counting and moving, and is marked on both sides side by side. At most
/// <see cref="TextSearch.MaxMatches"/> places. No Avalonia types; the diff control draws <see cref="On"/>.
/// <para>
/// Cost: one pass over both sides' lines (an <c>IndexOf</c> per line, then per place) and one layout of the whole file
/// for the order (a caller searching per keystroke passes it, built once); at the viewer's caps (1 MB and 20,000 lines a side) that is a few milliseconds
/// (<c>DiffMatchesTests</c> measures the 20,000-line stress shape).
/// </para>
/// </summary>
public sealed class DiffMatches
{
    private readonly Dictionary<int, CharRange[]> _old;
    private readonly Dictionary<int, CharRange[]> _new;

    private DiffMatches(string? query, List<DiffMatch> all, Dictionary<int, CharRange[]> old, Dictionary<int, CharRange[]> @new)
    {
        Query = query;
        All = all;
        _old = old;
        _new = @new;
    }

    /// <summary>Nothing highlighted.</summary>
    public static DiffMatches None { get; } = new(null, [], [], []);

    /// <summary>The word or text searched for; null for <see cref="None"/>.</summary>
    public string? Query { get; }

    /// <summary>Every place, in the order the whole file shows them.</summary>
    public IReadOnlyList<DiffMatch> All { get; }

    public int Count => All.Count;

    /// <summary>Whether the search stopped at <see cref="TextSearch.MaxMatches"/>.</summary>
    public bool IsCapped => All.Count >= TextSearch.MaxMatches;

    /// <summary>The places on one line of a side (for drawing), or none.</summary>
    public IReadOnlyList<CharRange> On(DiffSide side, int line) =>
        (side == DiffSide.Left ? _old : _new).GetValueOrDefault(line) ?? [];

    /// <summary>
    /// The matching word's places: whole words, case-sensitive (<see cref="WordMatch"/>); none for a word that is not one.
    /// <paramref name="whole"/> is the file laid out with every region open in <paramref name="mode"/> (built when null),
    /// so a caller searching again and again lays it out once.
    /// </summary>
    public static DiffMatches OfWord(FileDiff diff, DiffMode mode, string? word, DiffLayout? whole = null) =>
        WordMatch.WordOf(word) is { } valid ? Search(diff, mode, valid, (line, into) => WordMatch.FindIn(line, valid, into), whole) : None;

    /// <summary>The find box's places: anywhere in a line, ignoring case unless <paramref name="matchCase"/> (<paramref name="whole"/> as in <see cref="OfWord"/>).</summary>
    public static DiffMatches OfText(FileDiff diff, DiffMode mode, string? query, bool matchCase, DiffLayout? whole = null) =>
        string.IsNullOrEmpty(query) ? None : Search(diff, mode, query, (line, into) => TextSearch.FindIn(line, query, matchCase, into), whole);

    /// <summary>The index of the first place at or after <paramref name="position"/> (a side's 1-based line), or 0.</summary>
    public int FirstFrom(DiffLayout layout, int row)
    {
        ArgumentNullException.ThrowIfNull(layout);
        for (var i = 0; i < All.Count; i++)
        {
            if (layout.RowOf(All[i].Position) >= row)
            {
                return i;
            }
        }

        return 0;
    }

    private static DiffMatches Search(FileDiff diff, DiffMode mode, string query, Action<string, List<CharRange>> find, DiffLayout? whole)
    {
        ArgumentNullException.ThrowIfNull(diff);
        if (whole is not null && (!ReferenceEquals(whole.Diff, diff) || whole.Mode != mode))
        {
            throw new ArgumentException("The whole layout is of another file or mode.", nameof(whole));
        }

        var all = new List<DiffMatch>();
        var old = new Dictionary<int, CharRange[]>();
        var @new = new Dictionary<int, CharRange[]>();
        var found = new List<CharRange>();

        void Line(DiffSide side, int line, int alsoOld)
        {
            var room = TextSearch.MaxMatches - all.Count;
            if (room <= 0)
            {
                return;
            }

            found.Clear();
            var text = side == DiffSide.Left ? diff.Old.Lines[line] : diff.New.Lines[line];
            find(text, found);
            if (found.Count == 0)
            {
                return;
            }

            // At the cap the line keeps only the places counted: what is drawn is what is counted and reached.
            if (found.Count > room)
            {
                found.RemoveRange(room, found.Count - room);
            }

            var ranges = found.ToArray();
            (side == DiffSide.Left ? old : @new)[line] = ranges;
            if (alsoOld >= 0)
            {
                old[alsoOld] = ranges;
            }

            foreach (var range in ranges)
            {
                all.Add(new DiffMatch(side, line, range.Start, range.Length));
            }
        }

        // The whole file laid out (every region open) gives the order the places show in.
        foreach (var row in (whole ?? DiffLayout.Build(diff, mode, openAll: true)).Rows)
        {
            if (all.Count >= TextSearch.MaxMatches)
            {
                break;
            }

            switch (row.Kind)
            {
                case DiffRowKind.Context:
                    Line(DiffSide.Right, row.NewLine, row.OldLine);
                    break;
                case DiffRowKind.Removed:
                    Line(DiffSide.Left, row.OldLine, -1);
                    break;
                case DiffRowKind.Added:
                    Line(DiffSide.Right, row.NewLine, -1);
                    break;
                case DiffRowKind.Changed:
                    Line(DiffSide.Left, row.OldLine, -1);
                    Line(DiffSide.Right, row.NewLine, -1);
                    break;
            }
        }

        return new DiffMatches(query, all, old, @new);
    }
}
