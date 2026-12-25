namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>What becomes of one place where a text was changed.</summary>
public enum MergeChoice
{
    /// <summary>The lines as they are in my text.</summary>
    Mine,

    /// <summary>The lines as they are in the other text.</summary>
    Theirs,

    /// <summary>The other text's lines, then mine.</summary>
    Both,
}

/// <summary>A run of lines of two texts written from the same one: the same in all three, or changed by one or both.</summary>
/// <param name="Base">The lines they were written from.</param>
/// <param name="Mine">Those of my text.</param>
/// <param name="Theirs">Those of the other text.</param>
/// <param name="IsMine">Whether my text changed something in it.</param>
/// <param name="IsTheirs">Whether the other text did.</param>
public sealed record MergePart(IReadOnlyList<string> Base, IReadOnlyList<string> Mine, IReadOnlyList<string> Theirs, bool IsMine, bool IsTheirs)
{
    public bool IsChanged => IsMine || IsTheirs;

    /// <summary>Both changed it: which lines to keep is for a person to say.</summary>
    public bool IsTouching => IsMine && IsTheirs;
}

/// <summary>
/// Two texts written from the same one, put together by lines. Changes touch when they are on the same lines or right beside
/// each other, also when both are the same: nothing then says which to keep, and no line is ever left out by itself.
/// </summary>
/// <param name="Parts">All of it, in the text's order.</param>
public sealed record LineMerge(IReadOnlyList<MergePart> Parts)
{
    // Over it, what is left of a comparison counts as changed: the changes then touch, and a person chooses.
    private static readonly TimeSpan _budget = TimeSpan.FromSeconds(1);

    /// <summary>Whether no change of one touches one of the other.</summary>
    public bool IsClean => !Parts.Any(p => p.IsTouching);

    /// <summary>The places where something changed.</summary>
    public IReadOnlyList<MergePart> Changes => [.. Parts.Where(p => p.IsChanged)];

    public static LineMerge Of(string before, string mine, string theirs)
    {
        var (was, my, their) = (Split(before), Split(mine), Split(theirs));
        var changes = Changed(was, my, isMine: true).Concat(Changed(was, their, isMine: false)).OrderBy(c => c.Start).ThenBy(c => c.End).ToList();
        List<MergePart> parts = [];
        var (at, myShift, theirShift) = (0, 0, 0);
        for (var i = 0; i < changes.Count;)
        {
            var (start, end) = (changes[i].Start, changes[i].End);
            var (myGrowth, theirGrowth) = (0, 0);
            var (isMine, isTheirs) = (false, false);

            // One line that nobody changed between two changes keeps them apart; with none they are one.
            for (; i < changes.Count && changes[i].Start <= end; i++)
            {
                var change = changes[i];
                end = Math.Max(end, change.End);
                if (change.IsMine)
                {
                    (isMine, myGrowth) = (true, myGrowth + change.Growth);
                }
                else
                {
                    (isTheirs, theirGrowth) = (true, theirGrowth + change.Growth);
                }
            }

            AddSame(at, start);
            parts.Add(new(
                was[start..end],
                my[(start + myShift)..(end + myShift + myGrowth)],
                their[(start + theirShift)..(end + theirShift + theirGrowth)],
                isMine,
                isTheirs));
            (at, myShift, theirShift) = (end, myShift + myGrowth, theirShift + theirGrowth);
        }

        AddSame(at, was.Length);
        return new(parts);

        void AddSame(int from, int to)
        {
            if (to > from)
            {
                parts.Add(new(was[from..to], was[from..to], was[from..to], false, false));
            }
        }
    }

    /// <summary>
    /// The text with <paramref name="choose"/> asked for each place both changed; what one of them changed is as they wrote it.
    /// Its lines end with a line feed.
    /// </summary>
    public string Text(Func<MergePart, MergeChoice> choose)
    {
        ArgumentNullException.ThrowIfNull(choose);
        return string.Join('\n', Parts.SelectMany(p => LinesOf(p, choose)));
    }

    /// <summary>
    /// The same with every change of mine to be chosen, for when mine may have been in the other text before and been taken out of
    /// it: nothing tells that from a text that never had it.
    /// </summary>
    public LineMerge WithMineInDoubt() => new([.. Parts.Select(p => p.IsMine ? p with { IsTheirs = true } : p)]);

    /// <summary>The text with every change of both, or null when some of them touch.</summary>
    public string? Clean() => IsClean ? Text(_ => throw new System.Diagnostics.UnreachableException()) : null;

    private static IEnumerable<string> LinesOf(MergePart part, Func<MergePart, MergeChoice> choose)
    {
        if (!part.IsTouching)
        {
            return part.IsMine ? part.Mine : part.Theirs;
        }

#pragma warning disable CS8524 // A number that is none of the names.
        return choose(part) switch
        {
            MergeChoice.Mine => part.Mine,
            MergeChoice.Theirs => part.Theirs,
            MergeChoice.Both => [.. part.Theirs, .. part.Mine],
        };
#pragma warning restore CS8524
    }

    private static string[] Split(string text) => LineBreaks.Normalize(text).Split('\n');

    // Runs of lines that differ, with at least one line that is the same between two of them.
    private static List<Change> Changed(string[] was, string[] now, bool isMine)
    {
        List<Change> changes = [];
        foreach (var span in TextChanges.Compare(was, now, _budget))
        {
            var (length, growth) = span.Kind switch
            {
                DiffSpanKind.Deleted => (span.Length, -span.Length),
                DiffSpanKind.Inserted => (0, span.Length),
                _ => (0, 0), // equal: no change
            };
            if (growth == 0)
            {
                continue;
            }

            if (changes is [.., var last] && last.End == span.OldStart)
            {
                changes[^1] = last with { End = span.OldStart + length, Growth = last.Growth + growth };
            }
            else
            {
                changes.Add(new(span.OldStart, span.OldStart + length, growth, isMine));
            }
        }

        return changes;
    }

    // The lines of the first text from Start to before End became Growth more (or fewer).
    private readonly record struct Change(int Start, int End, int Growth, bool IsMine);
}
