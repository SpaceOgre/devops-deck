namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>
/// A run of lines that changed: <see cref="OldCount"/> lines of the old side from <see cref="OldStart"/> replaced by
/// <see cref="NewCount"/> lines of the new side from <see cref="NewStart"/> (0-based; one count may be 0).
/// </summary>
public readonly record struct DiffBlock(int OldStart, int OldCount, int NewStart, int NewCount);

/// <summary>Characters of a line that changed: from <see cref="Start"/>, <see cref="Length"/> of them.</summary>
public readonly record struct CharRange(int Start, int Length);

/// <summary>
/// Two sides of a file and what changed between them, line by line (<see cref="MyersDiff"/>), and inside each changed
/// line that has a partner on the other side, word by word. A line end change alone (CRLF to LF) changes no line: it is
/// said once (<see cref="LineEndingNote"/>). Lines are compared as text; a different last line end (one side has a
/// newline at the end of the file, the other not) makes the last lines differ, as git shows it. No Avalonia types:
/// built off the UI thread, and tests read it.
/// </summary>
public sealed class FileDiff
{
    /// <summary>A changed line whose partner shares less than this part of its characters is shown as changed whole, without word highlights.</summary>
    public const double MinSharedForWords = 0.3;

    /// <summary>Lines longer than this get no word highlights (minified files).</summary>
    public const int MaxWordLineLength = 2000;

    private FileDiff(
        DiffText oldText,
        DiffText newText,
        IReadOnlyList<DiffSpan> spans,
        IReadOnlyList<DiffBlock> blocks,
        Dictionary<int, CharRange[]> oldWords,
        Dictionary<int, CharRange[]> newWords)
    {
        Old = oldText;
        New = newText;
        Spans = spans;
        Blocks = blocks;
        _oldWords = oldWords;
        _newWords = newWords;
    }

    private readonly Dictionary<int, CharRange[]> _oldWords;
    private readonly Dictionary<int, CharRange[]> _newWords;

    public DiffText Old { get; }

    public DiffText New { get; }

    /// <summary>The line runs, equal, deleted or inserted, covering both sides in order.</summary>
    public IReadOnlyList<DiffSpan> Spans { get; }

    /// <summary>The changes, in order: each a deleted run, an inserted run, or one replaced by the other.</summary>
    public IReadOnlyList<DiffBlock> Blocks { get; }

    public int Added => Blocks.Sum(b => b.NewCount);

    public int Removed => Blocks.Sum(b => b.OldCount);

    /// <summary>Whether the two sides differ only in their line ends (nothing else to show).</summary>
    public bool OnlyLineEndingsChanged => Blocks.Count == 0 && Old.Endings != New.Endings && Old.Lines.Count > 0;

    /// <summary>
    /// The line ends in words when they changed (<c>Line endings changed: CRLF → LF.</c>, with "only" when nothing else
    /// did), else null. Changed line ends are never shown as changed lines.
    /// </summary>
    public string? LineEndingNote =>
        Old.Endings == New.Endings || Old.EndingsName is null || New.EndingsName is null
            ? null
            : OnlyLineEndingsChanged
                ? $"Only the line endings changed: {Old.EndingsName} → {New.EndingsName}. No line is shown as changed."
                : $"Line endings also changed: {Old.EndingsName} → {New.EndingsName}; lines are compared without them.";

    /// <summary>The encoding in words when it changed (<c>Encoding changed: UTF-8 with BOM → UTF-8.</c>), else null.</summary>
    public string? EncodingNote =>
        Old.Encoding is TextEncodingKind.None || New.Encoding is TextEncodingKind.None || Old.Encoding == New.Encoding
            ? null
            : $"Encoding changed: {Old.EncodingName} → {New.EncodingName}.";

    /// <summary>Whether the newline at the end of the file was added or removed (the last lines then differ).</summary>
    public bool NewlineAtEndChanged => Old.Lines.Count > 0 && New.Lines.Count > 0 && Old.EndsWithNewline != New.EndsWithNewline;

    /// <summary>The changed characters of old line <paramref name="index"/> (0-based), or none: the line changed whole, or not at all.</summary>
    public IReadOnlyList<CharRange> OldWords(int index) => _oldWords.GetValueOrDefault(index) ?? [];

    /// <summary>The changed characters of new line <paramref name="index"/> (0-based), or none.</summary>
    public IReadOnlyList<CharRange> NewWords(int index) => _newWords.GetValueOrDefault(index) ?? [];

    /// <summary>Compares two sides. Slow for large files: call it off the UI thread.</summary>
    public static FileDiff Compute(DiffText oldText, DiffText newText, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(oldText);
        ArgumentNullException.ThrowIfNull(newText);

        // Lines interned to numbers; a last line without a newline is another line than the same text with one, when
        // only one side has it (so the change shows).
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var markEnd = oldText.EndsWithNewline != newText.EndsWithNewline;
        var a = Intern(oldText, ids, markEnd);
        var b = Intern(newText, ids, markEnd);
        var spans = MyersDiff.Compute(a, b, null, cancellationToken);
        var blocks = BlocksOf(spans);

        var oldWords = new Dictionary<int, CharRange[]>();
        var newWords = new Dictionary<int, CharRange[]>();
        foreach (var block in blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pairs = Math.Min(block.OldCount, block.NewCount);
            for (var i = 0; i < pairs; i++)
            {
                var (removed, added) = WordChanges(oldText.Lines[block.OldStart + i], newText.Lines[block.NewStart + i], cancellationToken);
                if (removed.Length > 0 || added.Length > 0)
                {
                    oldWords[block.OldStart + i] = removed;
                    newWords[block.NewStart + i] = added;
                }
            }
        }

        return new FileDiff(oldText, newText, spans, blocks, oldWords, newWords);
    }

    /// <summary>
    /// The changed characters of two partner lines, by words (<see cref="Words"/>): none on either side when they share
    /// too little (<see cref="MinSharedForWords"/>) or one is too long, so the line shows as changed whole.
    /// </summary>
    public static (CharRange[] Removed, CharRange[] Added) WordChanges(string oldLine, string newLine, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(oldLine);
        ArgumentNullException.ThrowIfNull(newLine);
        if (oldLine.Length > MaxWordLineLength || newLine.Length > MaxWordLineLength || oldLine == newLine)
        {
            return ([], []);
        }

        var oldWords = Words(oldLine);
        var newWords = Words(newLine);
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var a = oldWords.Select(w => Id(ids, oldLine.Substring(w.Start, w.Length))).ToArray();
        var b = newWords.Select(w => Id(ids, newLine.Substring(w.Start, w.Length))).ToArray();
        var spans = MyersDiff.Compute(a, b, null, cancellationToken);
        var shared = spans.Where(s => s.Kind == DiffSpanKind.Equal).Sum(s => Chars(oldWords, s.OldStart, s.Length));
        if (shared < MinSharedForWords * Math.Max(oldLine.Length, newLine.Length))
        {
            return ([], []);
        }

        var removed = Ranges(spans, DiffSpanKind.Deleted, oldWords, s => s.OldStart);
        var added = Ranges(spans, DiffSpanKind.Inserted, newWords, s => s.NewStart);
        return (removed, added);
    }

    /// <summary>
    /// A line's words for the word diff: runs of letters, digits and <c>_</c>; runs of white space; and every other
    /// character alone (so <c>a.b(c)</c> is five words).
    /// </summary>
    public static List<CharRange> Words(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var words = new List<CharRange>();
        var i = 0;
        while (i < line.Length)
        {
            var start = i;
            var c = line[i];
            if (IsWordChar(c))
            {
                while (i < line.Length && IsWordChar(line[i]))
                {
                    i++;
                }
            }
            else if (char.IsWhiteSpace(c))
            {
                while (i < line.Length && char.IsWhiteSpace(line[i]))
                {
                    i++;
                }
            }
            else
            {
                i += char.IsHighSurrogate(c) && i + 1 < line.Length ? 2 : 1;
            }

            words.Add(new CharRange(start, i - start));
        }

        return words;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static int[] Intern(DiffText text, Dictionary<string, int> ids, bool markEnd)
    {
        var result = new int[text.Lines.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var line = text.Lines[i];
            result[i] = Id(ids, markEnd && i == result.Length - 1 && !text.EndsWithNewline ? line + "\0no newline" : line);
        }

        return result;
    }

    private static int Id(Dictionary<string, int> ids, string value)
    {
        if (!ids.TryGetValue(value, out var id))
        {
            id = ids.Count;
            ids[value] = id;
        }

        return id;
    }

    private static List<DiffBlock> BlocksOf(IReadOnlyList<DiffSpan> spans)
    {
        var blocks = new List<DiffBlock>();
        var i = 0;
        while (i < spans.Count)
        {
            if (spans[i].Kind == DiffSpanKind.Equal)
            {
                i++;
                continue;
            }

            int oldStart = spans[i].OldStart, newStart = spans[i].NewStart, oldCount = 0, newCount = 0;
            while (i < spans.Count && spans[i].Kind != DiffSpanKind.Equal)
            {
                if (spans[i].Kind == DiffSpanKind.Deleted)
                {
                    oldCount += spans[i].Length;
                }
                else
                {
                    newCount += spans[i].Length;
                }

                i++;
            }

            blocks.Add(new DiffBlock(oldStart, oldCount, newStart, newCount));
        }

        return blocks;
    }

    private static int Chars(List<CharRange> words, int start, int count)
    {
        var sum = 0;
        for (var i = start; i < start + count; i++)
        {
            sum += words[i].Length;
        }

        return sum;
    }

    // Neighbouring changed words are one range.
    private static CharRange[] Ranges(IReadOnlyList<DiffSpan> spans, DiffSpanKind kind, List<CharRange> words, Func<DiffSpan, int> startOf)
    {
        var ranges = new List<CharRange>();
        foreach (var span in spans.Where(s => s.Kind == kind))
        {
            var first = words[startOf(span)];
            var last = words[startOf(span) + span.Length - 1];
            var range = new CharRange(first.Start, last.Start + last.Length - first.Start);
            if (ranges.Count > 0 && ranges[^1].Start + ranges[^1].Length == range.Start)
            {
                ranges[^1] = new CharRange(ranges[^1].Start, ranges[^1].Length + range.Length);
            }
            else
            {
                ranges.Add(range);
            }
        }

        return [.. ranges];
    }
}
