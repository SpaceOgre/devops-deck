namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// Which pages and home blocks show, in what order, and the page the app starts on: saved per user in
/// <c>settings.json</c> as <c>pages</c> (Settings › Pages). Every list holds keys; a key the app does not know is ignored,
/// and a page or block the lists do not name stands at its default place, on. An older file without the record means
/// everything on, in the app's own order. The Merge queue page's own switch stays where it was
/// (<see cref="MergeQueuePageSettings.ShowPage"/>), so it is not in <paramref name="Off"/>.
/// </summary>
/// <param name="Order">The page keys in the user's order (the rail's and the palette's); null: the app's own.</param>
/// <param name="Off">The keys of the pages turned off.</param>
/// <param name="Blocks">The keys of home's blocks in the user's order; null: the app's own.</param>
/// <param name="BlocksOff">The keys of home's blocks turned off.</param>
/// <param name="Start">The page to start on; null: home.</param>
public sealed record PageLayoutSettings(
    IReadOnlyList<string>? Order = null,
    IReadOnlyList<string>? Off = null,
    IReadOnlyList<string>? Blocks = null,
    IReadOnlyList<string>? BlocksOff = null,
    string? Start = null)
{
    public static PageLayoutSettings Default { get; } = new();

    public bool IsOff(string key) => Contains(Off, key);

    public bool IsBlockOff(string key) => Contains(BlocksOff, key);

    public PageLayoutSettings WithPage(string key, bool on) => this with { Off = Switch(Off, key, on) };

    public PageLayoutSettings WithBlock(string key, bool on) => this with { BlocksOff = Switch(BlocksOff, key, on) };

    /// <summary>
    /// <paramref name="defaults"/> in the order <paramref name="saved"/> gives: the saved keys that are among the defaults,
    /// then each default the saved order does not name, right after the default before it (at the start for the first).
    /// </summary>
    public static IReadOnlyList<string> Arrange(IReadOnlyList<string> defaults, IReadOnlyList<string>? saved)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        var result = new List<string>(defaults.Count);
        foreach (var key in saved ?? [])
        {
            if (defaults.FirstOrDefault(d => string.Equals(d, key, StringComparison.OrdinalIgnoreCase)) is { } known && !Contains(result, known))
            {
                result.Add(known);
            }
        }

        for (var i = 0; i < defaults.Count; i++)
        {
            if (!Contains(result, defaults[i]))
            {
                var before = i == 0 ? -1 : result.IndexOf(defaults[i - 1]);
                result.Insert(before + 1, defaults[i]);
            }
        }

        return result;
    }

    /// <summary><paramref name="order"/> with <paramref name="key"/> moved <paramref name="delta"/> places (kept inside the list).</summary>
    public static IReadOnlyList<string> Move(IReadOnlyList<string> order, string key, int delta)
    {
        ArgumentNullException.ThrowIfNull(order);
        var list = order.ToList();
        var from = list.FindIndex(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        if (from < 0)
        {
            return list;
        }

        var moved = list[from];
        list.RemoveAt(from);
        list.Insert(Math.Clamp(from + delta, 0, list.Count), moved);
        return list;
    }

    private static bool Contains(IReadOnlyList<string>? keys, string key) =>
        keys?.Any(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) == true;

    private static List<string>? Switch(IReadOnlyList<string>? off, string key, bool on)
    {
        var list = (off ?? []).Where(k => k is not null && !string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!on)
        {
            list.Add(key);
        }

        return list.Count == 0 ? null : list;
    }
}
