using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Shared.Edits;

/// <summary>The lines of a text and how each ends: a box writes its own endings, and an edit must not change those of lines nobody touched.</summary>
public static class TextLines
{
    // Runs while a dialog is open: a text that takes longer counts as replaced.
    private static readonly TimeSpan _budget = TimeSpan.FromMilliseconds(100);

    /// <summary>Whether two texts are the same but for the way their lines end.</summary>
    public static bool AreSame(string a, string b) => string.Equals(Unified(a), Unified(b), StringComparison.Ordinal);

    /// <summary><paramref name="text"/> with every line ended by a line feed. Only the two usual endings: other characters stay.</summary>
    public static string Unified(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    /// <summary>The runs of lines that turn <paramref name="old"/> into <paramref name="now"/>.</summary>
    public static IReadOnlyList<DiffSpan> Compare(IReadOnlyList<string> old, IReadOnlyList<string> now)
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        int NumberOf(string line) => numbers.TryGetValue(line, out var number) ? number : numbers[line] = numbers.Count;
        return MyersDiff.Compute([.. old.Select(NumberOf)], [.. now.Select(NumberOf)], _budget);
    }

    /// <summary>
    /// <paramref name="text"/> with its lines ended as in <paramref name="before"/>: a line that is not changed keeps its own
    /// ending, a changed one that of the line it takes the place of, and a new one the most usual.
    /// </summary>
    public static string WithEndingsOf(string text, string before)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(before);
        var now = Unified(text).Split('\n');
        var old = Unified(before).Split('\n');
        var was = EndingsOf(before);
        var usual = was.GroupBy(e => e).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "\n";
        if (was.All(e => e == usual))
        {
            return string.Join(usual, now);
        }

        var endings = new string?[now.Length];
        List<int> removed = [];
        List<int> added = [];
        foreach (var span in Compare(old, now))
        {
            switch (span.Kind)
            {
                case DiffSpanKind.Deleted:
                    removed.AddRange(Enumerable.Range(span.OldStart, span.Length));
                    break;
                case DiffSpanKind.Inserted:
                    added.AddRange(Enumerable.Range(span.NewStart, span.Length));
                    break;
                default:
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
}
