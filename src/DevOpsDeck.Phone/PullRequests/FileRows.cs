using System.Globalization;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.Phone.PullRequests;

/// <summary>A row of one file's changes on a phone: one column.</summary>
public abstract record FileRow;

public enum LineChange
{
    None,
    Added,
    Removed,
}

/// <summary>A line of code: its number, whether it was added or removed, its text, its colours and the words that changed.</summary>
public sealed record CodeRow(string Number, LineChange Change, string Text, IReadOnlyList<SyntaxToken> Tokens, IReadOnlyList<CharRange> Words) : FileRow
{
    /// <summary>What a line of a log is (an error, a command), which gives its colour; plain for code.</summary>
    public LogLineKind Log { get; init; }
}

/// <summary>Unchanged lines left out; <paramref name="Key"/> opens them.</summary>
public sealed record GapRow(int Count, int Key) : FileRow;

/// <summary>A sentence about the file: its encoding changed, no newline at its end.</summary>
public sealed record NoteRow(string Text) : FileRow;

/// <summary>A thread: under its line, or above the first one. <paramref name="Where"/> is what its place does not say.</summary>
public sealed record ThreadRow(PullRequestThread Thread, string? Where) : FileRow;

public static class FileRows
{
    /// <summary>The most characters drawn of one line. A minified file is one line of a million.</summary>
    public const int MaxLineCharacters = 3000;

    /// <summary>
    /// The rows of <paramref name="loaded"/> with the threads on the file, placed by the desktop's rules
    /// (<see cref="DiffThreads"/>): on the file and on an earlier version of it above the first line, the others under
    /// theirs, which shows even when nothing changed there.
    /// </summary>
    /// <param name="loaded">The file.</param>
    /// <param name="threads">The pull request's threads.</param>
    /// <param name="iteration">The version of the files that <paramref name="loaded"/> is of (0: not known).</param>
    /// <param name="opened">The gaps opened, by <see cref="GapRow.Key"/>.</param>
    /// <param name="openAll">Every gap is open.</param>
    public static IReadOnlyList<FileRow> Build(LoadedFileDiff loaded, IEnumerable<PullRequestThread> threads, int iteration, IReadOnlySet<int> opened, bool openAll = false)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        var file = loaded.File;
        var here = threads.Where(t => DiffThreads.IsOn(t, file)).OrderBy(t => t.Id).ToList();
        var rows = new List<FileRow>(loaded.Notes.Select(n => new NoteRow(n)));
        if (loaded.Diff is not { } diff)
        {
            rows.Add(new NoteRow(loaded.Reason ?? "There is no diff to show."));
            rows.AddRange(here.Select(t => new ThreadRow(t, t.Location ?? "On the file")));
            return rows;
        }

        var layout = DiffLayout.Build(diff, DiffMode.Unified, opened, openAll, pinned: [.. DiffThreads.Pins(here, file, iteration)]);
        var placed = here.Select(t => Place(layout, t, file, iteration)).ToLookup(p => (p.Place, p.Row));
        rows.AddRange(placed[(DiffThreadPlace.File, -1)].Select(p => p.Shown));
        if (placed[(DiffThreadPlace.Earlier, -1)].ToList() is { Count: > 0 } earlier)
        {
            rows.Add(new NoteRow(DiffThreads.EarlierHeading));
            rows.AddRange(earlier.Select(p => p.Shown));
        }

        for (var i = 0; i < layout.Rows.Count; i++)
        {
            rows.AddRange(Row(loaded, diff, layout.Rows[i]));

            // Both sides of an unchanged line are one row here: the original's first, as on the desktop.
            rows.AddRange(placed[(DiffThreadPlace.Line, i)].OrderBy(p => p.Shown.Thread.Anchor!.Side).Select(p => p.Shown));
        }

        return rows;
    }

    private static (DiffThreadPlace Place, int Row, ThreadRow Shown) Place(DiffLayout layout, PullRequestThread thread, ChangedFile file, int iteration)
    {
        var place = DiffThreads.Classify(thread, file, iteration);
        var row = place == DiffThreadPlace.Line && thread.Anchor is { } anchor ? layout.RowOf(new DiffPosition(anchor.Side, anchor.EndLine)) : -1;
        if (place == DiffThreadPlace.Line && row < 0)
        {
            // A line this version does not have.
            place = DiffThreadPlace.Earlier;
        }

        return (place, row, new ThreadRow(thread, DiffThreads.PlaceText(place, thread, file, iteration)));
    }

    private static IEnumerable<FileRow> Row(LoadedFileDiff loaded, FileDiff diff, DiffRow row) => row.Kind switch
    {
        DiffRowKind.Gap => [new GapRow(row.Count, DiffLayout.GapKey(row))],
        DiffRowKind.NoNewline => [new NoteRow("No newline at the end of the file")],
        DiffRowKind.Removed => Line(row.OldLine, LineChange.Removed, diff.Old.Lines[row.OldLine],
            loaded.OldTokens?[row.OldLine] ?? [], diff.OldWords(row.OldLine)),
        DiffRowKind.Context or DiffRowKind.Added or DiffRowKind.Changed => Line(row.NewLine, row.Kind == DiffRowKind.Added ? LineChange.Added : LineChange.None, diff.New.Lines[row.NewLine],
            loaded.NewTokens?[row.NewLine] ?? [], row.Kind == DiffRowKind.Added ? diff.NewWords(row.NewLine) : []),
    };

    // A line cut off says so in a row of its own, where wrapping and moving sideways do not hide it.
    internal static IEnumerable<FileRow> Line(int line, LineChange change, string text, SyntaxToken[] tokens, IReadOnlyList<CharRange> words)
    {
        var number = (line + 1).ToString(CultureInfo.InvariantCulture);
        if (text.Length <= MaxLineCharacters)
        {
            return [new CodeRow(number, change, text, tokens, words)];
        }

        // Not in the middle of a character that takes two.
        var end = char.IsHighSurrogate(text[MaxLineCharacters - 1]) ? MaxLineCharacters - 1 : MaxLineCharacters;
        var shown = new List<SyntaxToken>();
        for (var (at, i) = (0, 0); i < tokens.Length && at < end; at += tokens[i++].Length)
        {
            shown.Add(tokens[i]);
        }

        return
        [
            new CodeRow(number, change, text[..end], shown, [.. words.Where(w => w.Start < end)]),
            new NoteRow($"Line {number} goes on for {(text.Length - end).ToString("N0", CultureInfo.InvariantCulture)} more characters, which are not shown here"),
        ];
    }
}
