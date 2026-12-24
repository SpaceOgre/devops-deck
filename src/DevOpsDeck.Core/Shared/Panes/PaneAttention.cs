using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>What needs attention first in a pane (<c>AttentionBox</c>): the most important thing, then what comes under it.</summary>
/// <param name="Status">The box's icon and edge.</param>
/// <param name="Title">The most important thing, in words.</param>
/// <param name="Detail">What comes under it, a line each; null for nothing.</param>
public sealed record PaneAttention(StatusKind Status, string Title, string? Detail = null)
{
    /// <summary>How much older than its list what a pane shows may be before its time stands out.</summary>
    public static readonly TimeSpan OldAfter = TimeSpan.FromMinutes(2);

    /// <summary>Whether what was read at <paramref name="read"/> is much older than its list, read at <paramref name="list"/>; never when either is not known.</summary>
    public static bool IsMuchOlder(DateTimeOffset? read, DateTimeOffset? list) => list - read > OldAfter;

    /// <summary>
    /// The box for <paramref name="lines"/>, the most important first; null without any. A long first line keeps its first
    /// sentence as the title. Nothing is left out.
    /// </summary>
    public static PaneAttention? Of(StatusKind status, IEnumerable<string?> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var all = lines.OfType<string>().SelectMany(l => l.Split('\n')).Where(l => l.Length > 0).ToList();
        if (all.Count == 0)
        {
            return null;
        }

        var end = all[0].IndexOf(". ", StringComparison.Ordinal);
        var (title, rest) = end < 0 ? (all[0], null) : (all[0][..(end + 1)], all[0][(end + 2)..]);
        var under = (rest is null ? all.Skip(1) : all.Skip(1).Prepend(rest)).ToList();
        return new PaneAttention(status, title, under.Count == 0 ? null : string.Join('\n', under));
    }
}
