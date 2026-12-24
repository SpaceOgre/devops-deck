using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.WorkItems;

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
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        int NumberOf(string line) => numbers.TryGetValue(line, out var number) ? number : numbers[line] = numbers.Count;
        var spans = MyersDiff.Compute([.. old.Select(NumberOf)], [.. now.Select(NumberOf)], _budget);
        return new TextChanges(
        [
            .. spans.SelectMany(s => s.Kind switch
            {
                DiffSpanKind.Deleted => old.Skip(s.OldStart).Take(s.Length).Select(l => new ChangedLine(false, l)),
                DiffSpanKind.Inserted => now.Skip(s.NewStart).Take(s.Length).Select(l => new ChangedLine(true, l)),
                _ => [],
            }),
        ]);
    }

    private static string[] Split(string text) => text.Length == 0 ? [] : EditedChanges.Lines(text).Split('\n');
}
