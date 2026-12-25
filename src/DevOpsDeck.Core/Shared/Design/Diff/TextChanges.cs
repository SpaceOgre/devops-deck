using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>One line a change of a long text added or removed.</summary>
/// <param name="IsAdded">Added, else removed.</param>
/// <param name="Text">The line.</param>
public sealed record ChangedLine(bool IsAdded, string Text)
{
    public string Mark => IsAdded ? "+" : "−";

    /// <summary>The line as it shows: an empty one says so.</summary>
    public string Shown => Text.Length == 0 ? "(empty line)" : Text;

    public string AccessibleName => $"{(IsAdded ? "Added" : "Removed")}: {Shown}";
}

/// <summary>What a change of a long text added and removed, line by line.</summary>
/// <param name="Lines">The lines, in the text's order.</param>
public sealed record TextChanges(IReadOnlyList<ChangedLine> Lines)
{
    // Runs while the review opens: a text that takes longer shows as replaced.
    private static readonly TimeSpan _budget = TimeSpan.FromMilliseconds(100);

    // Over it a line nobody touched may get another ending: that is worth a moment.
    private static readonly TimeSpan _endingsBudget = TimeSpan.FromSeconds(1);

    /// <summary><c>2 lines added, 1 removed</c>.</summary>
    public string Summary
    {
        get
        {
            var added = Lines.Count(l => l.IsAdded);
            var removed = Lines.Count - added;
            return (added, removed) switch
            {
                (0, 0) => "Only its line endings changed",
                (_, 0) => $"{WordText.Count(added, "line")} added",
                (0, _) => $"{WordText.Count(removed, "line")} removed",
                _ => $"{WordText.Count(added, "line")} added, {removed.ToString(System.Globalization.CultureInfo.InvariantCulture)} removed",
            };
        }
    }

    public static TextChanges Between(string before, string after)
    {
        var (old, now) = (Split(before), Split(after));
        return new TextChanges(
        [
            .. Compare(old, now).SelectMany(s => s.Kind switch
            {
                DiffSpanKind.Deleted => old.Skip(s.OldStart).Take(s.Length).Select(l => new ChangedLine(false, l)),
                DiffSpanKind.Inserted => now.Skip(s.NewStart).Take(s.Length).Select(l => new ChangedLine(true, l)),
                DiffSpanKind.Equal => [],
            }),
        ]);
    }

    /// <summary>
    /// <paramref name="text"/> with its lines ended as in <paramref name="before"/>: a line that is not changed keeps its own
    /// ending, a changed one that of the line it takes the place of, and a new one the most usual.
    /// </summary>
    public static string WithEndingsOf(string text, string before)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(before);
        var now = LineBreaks.Normalize(text).Split('\n');
        var old = LineBreaks.Normalize(before).Split('\n');
        var was = EndingsOf(before);
        var usual = was.GroupBy(e => e).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "\n";
        if (was.All(e => e == usual))
        {
            return string.Join(usual, now);
        }

        var endings = new string?[now.Length];
        List<int> removed = [];
        List<int> added = [];
        foreach (var span in Compare(old, now, _endingsBudget))
        {
            switch (span.Kind)
            {
                case DiffSpanKind.Deleted:
                    removed.AddRange(Enumerable.Range(span.OldStart, span.Length));
                    break;
                case DiffSpanKind.Inserted:
                    added.AddRange(Enumerable.Range(span.NewStart, span.Length));
                    break;
                case DiffSpanKind.Equal:
                    Pair();
                    for (var i = 0; i < span.Length; i++)
                    {
                        endings[span.NewStart + i] = was.ElementAtOrDefault(span.OldStart + i);
                    }

                    break;
            }
        }

        Pair();
        var written = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < now.Length - 1; i++)
        {
            // A lone carriage return and the line feed of an empty line after it would read as one ending: that line would be gone.
            var ending = endings[i] ?? usual;
            var joins = ending == "\r" && now[i + 1].Length == 0 && i + 1 < now.Length - 1 && (endings[i + 1] ?? usual) == "\n";
            written.Append(now[i]).Append(joins ? "\n" : ending);
        }

        return written.Append(now[^1]).ToString();

        void Pair()
        {
            foreach (var (from, to) in removed.Zip(added))
            {
                endings[to] = was.ElementAtOrDefault(from);
            }

            removed.Clear();
            added.Clear();
        }
    }

    // One ending for each line but the last.
    private static List<string> EndingsOf(string text)
    {
        List<string> endings = [];
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                endings.Add("\r\n");
                i++;
            }
            else if (text[i] is '\r' or '\n')
            {
                endings.Add(text[i].ToString());
            }
        }

        return endings;
    }

    /// <summary>What was deleted and inserted between two texts' lines, in their order.</summary>
    /// <param name="old">The lines before.</param>
    /// <param name="now">The lines after.</param>
    /// <param name="budget">How long it may take: over it, the rest counts as replaced.</param>
    internal static IReadOnlyList<DiffSpan> Compare(string[] old, string[] now, TimeSpan? budget = null)
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        int NumberOf(string line) => numbers.TryGetValue(line, out var number) ? number : numbers[line] = numbers.Count;
        return MyersDiff.Compute([.. old.Select(NumberOf)], [.. now.Select(NumberOf)], budget ?? _budget);
    }

    private static string[] Split(string text) => text.Length == 0 ? [] : LineBreaks.Normalize(text).Split('\n');
}
