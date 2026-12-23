using System.Globalization;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.TextFind;

namespace DevOpsDeck.App.Shared.Design.LogText;

/// <summary>
/// Which lines of a <see cref="LogDocument"/> show: every line but the end-of-group lines and the lines of a folded group
/// (its title stays). A group starts folded, as Azure DevOps shows it, unless an error or a warning is inside. Holds no
/// Avalonia types; the log view draws <see cref="Rows"/>.
/// </summary>
public sealed class LogOutline
{
    private readonly bool[] _folded;
    private int[] _rows = [];

    public LogOutline(LogDocument document)
    {
        Document = document ?? throw new ArgumentNullException(nameof(document));
        _folded = [.. document.Groups.Select(g => g.Closed && !g.HasProblem)];
        Rebuild();
    }

    public LogDocument Document { get; }

    /// <summary>The indexes of the lines shown, in order.</summary>
    public IReadOnlyList<int> Rows => _rows;

    /// <summary>Whether group <paramref name="group"/> is folded.</summary>
    public bool IsFolded(int group) => group >= 0 && group < _folded.Length && _folded[group];

    /// <summary>Whether the line at <paramref name="index"/> is a group's title (a click on it folds or opens the group).</summary>
    public bool IsGroupTitle(int index) =>
        index >= 0 && index < Document.Lines.Count && Document.Lines[index].Kind == LogLineKind.Group;

    /// <summary>Folds or opens group <paramref name="group"/>.</summary>
    public void Toggle(int group)
    {
        if (group < 0 || group >= _folded.Length)
        {
            return;
        }

        _folded[group] = !_folded[group];
        Rebuild();
    }

    /// <summary>Opens the group that holds the line at <paramref name="index"/>, so it shows; returns its row.</summary>
    public int Reveal(int index)
    {
        if (index < 0 || index >= Document.Lines.Count)
        {
            return -1;
        }

        var group = Document.Lines[index].Group;
        if (group >= 0 && _folded[group] && Document.Groups[group].Start != index)
        {
            _folded[group] = false;
            Rebuild();
        }

        return RowOf(index);
    }

    /// <summary>The row that shows the line at <paramref name="index"/>, or -1 when it is folded away.</summary>
    public int RowOf(int index)
    {
        var row = Array.BinarySearch(_rows, index);
        return row >= 0 ? row : -1;
    }

    /// <summary>
    /// Keeps the folds of <paramref name="before"/>, a reading of the same log, for the groups that start on the same line
    /// number (a running log read again).
    /// </summary>
    public void KeepFoldsOf(LogOutline before)
    {
        ArgumentNullException.ThrowIfNull(before);
        var folded = new Dictionary<long, bool>();
        for (var g = 0; g < before.Document.Groups.Count; g++)
        {
            folded[before.Document.Lines[before.Document.Groups[g].Start].Number] = before._folded[g];
        }

        for (var g = 0; g < Document.Groups.Count; g++)
        {
            if (folded.TryGetValue(Document.Lines[Document.Groups[g].Start].Number, out var f))
            {
                _folded[g] = f;
            }
        }

        Rebuild();
    }

    private void Rebuild()
    {
        var rows = new List<int>(Document.Lines.Count);
        var lines = Document.Lines;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Kind == LogLineKind.EndGroup)
            {
                continue;
            }

            if (line.Group >= 0 && _folded[line.Group] && Document.Groups[line.Group].Start != i)
            {
                continue;
            }

            rows.Add(i);
        }

        _rows = [.. rows];
    }
}

/// <summary>One place a search found: the line's index and where in its text.</summary>
public readonly record struct LogMatch(int Line, int Start, int Length);

/// <summary>
/// Finds text in a log's lines (not in their times), ignoring case unless asked: the shared <see cref="TextSearch"/> over
/// the log's lines, skipping the end-of-group lines no row shows. Pure; tests call it.
/// </summary>
public static class LogSearch
{
    /// <summary>The most places a search finds; the count says "10000+" past it.</summary>
    public const int MaxMatches = TextSearch.MaxMatches;

    /// <summary>Every place <paramref name="query"/> appears, in order, at most <see cref="MaxMatches"/>; none for an empty query.</summary>
    public static IReadOnlyList<LogMatch> Find(LogDocument document, string? query, bool matchCase = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrEmpty(query))
        {
            return [];
        }

        var matches = new List<LogMatch>();
        var found = new List<CharRange>();
        for (var i = 0; i < document.Lines.Count && matches.Count < MaxMatches; i++)
        {
            if (document.Lines[i].Kind == LogLineKind.EndGroup)
            {
                continue;
            }

            found.Clear();
            TextSearch.FindIn(document.Lines[i].Text, query, matchCase, found, MaxMatches - matches.Count);
            foreach (var range in found)
            {
                matches.Add(new LogMatch(i, range.Start, range.Length));
            }
        }

        return matches;
    }

    /// <summary>
    /// The count beside the find box (<see cref="TextSearch.CountText"/>), except with places and none current yet: the
    /// job log keeps its own <c>0 of 12</c> there (the diff says <c>12 matches</c>). That happens when a running job's
    /// lines arrive after a search that found nothing (its place is kept).
    /// </summary>
    public static string CountText(int current, int count, bool hasQuery) =>
        hasQuery && count > 0 && current < 0
            ? $"0 of {count.ToString(CultureInfo.InvariantCulture)}{(count >= MaxMatches ? "+" : string.Empty)}"
            : TextSearch.CountText(current, count, hasQuery);
}
