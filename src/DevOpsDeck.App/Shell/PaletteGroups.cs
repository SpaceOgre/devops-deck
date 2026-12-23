namespace DevOpsDeck.App.Shell;

/// <summary>Where a palette command belongs; the order of the groups is the order <see cref="ShellCommands.Build"/> gives.</summary>
public enum PaletteGroupKind
{
    /// <summary>A picker's choices (<c>ShowChoices</c>): no heading, no limits.</summary>
    Choices,

    /// <summary>A direct action's Undo.</summary>
    Undo,

    /// <summary>One subject's commands: the list's selection or the side pane's tab.</summary>
    Subject,

    /// <summary>The items opened beside lately.</summary>
    Recent,

    /// <summary>The shown page's own commands.</summary>
    ThisPage,

    /// <summary>The pages.</summary>
    GoTo,

    /// <summary>The side pane's and the views' commands.</summary>
    Panes,

    /// <summary>Everything else: themes, help, settings, Exit.</summary>
    App,

    /// <summary>The row that searches Azure DevOps, and the groups of its results.</summary>
    Search,
}

/// <summary>A group of palette commands and how its rows look.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Heading">The muted line above its rows (and part of each row's accessible name); empty: none.</param>
/// <param name="Icon">The icon (a key in <c>Icons.axaml</c>) of a row that names none of its own.</param>
public sealed record PaletteGroup(PaletteGroupKind Kind, string Heading, string Icon)
{
    /// <summary>The most rows a group shows when the palette has just opened.</summary>
    public const int QuickLimit = 3;

    /// <summary>
    /// The row that opens the whole group (<c>All pages…</c>), shown under the just-opened rows when they leave some out;
    /// null: none.
    /// </summary>
    public string? AllTitle { get; init; }

    /// <summary>The subject the group is about (<c>!4821</c>): a row's detail that only repeats it is not shown.</summary>
    public string? Subject { get; init; }
}

/// <summary>A muted, unselectable line in a search group: reading, no results, or why it failed.</summary>
public sealed record PaletteNote(string Text);

/// <summary>
/// A second level of the palette: one group in full, every command (<see cref="Group"/> null), or the results of a search
/// (<see cref="IsSearch"/>).
/// </summary>
/// <param name="Name">The level's name, the text box's placeholder.</param>
/// <param name="Group">The group it shows; null: every command.</param>
public sealed record PaletteLevel(string Name, PaletteGroup? Group)
{
    /// <summary>The level of a search's results: the typed text stays in the box.</summary>
    public bool IsSearch { get; init; }
}

/// <summary>The muted, unselectable line above a group's rows.</summary>
public sealed record PaletteHeading(string Text);

/// <summary>A stretch of a row's title: <see cref="IsMatch"/> parts are emphasised.</summary>
public readonly record struct PaletteSegment(string Text, bool IsMatch);

/// <summary>A command as one row of the palette.</summary>
public sealed class PaletteEntry
{
    internal PaletteEntry(PaletteCommand command, IReadOnlyList<PaletteSegment> segments)
    {
        Command = command;
        Segments = segments;
    }

    public PaletteCommand Command { get; }

    /// <summary>The row's text: the command's title without its kind or subject prefix.</summary>
    public string Label => Command.Label ?? Command.Title;

    /// <summary>The row's text cut where the typed words match.</summary>
    public IReadOnlyList<PaletteSegment> Segments { get; }

    /// <summary>The row's icon (a key in <c>Icons.axaml</c>): the command's, else its group's.</summary>
    public string IconKey => Command.IconKey ?? Command.Group?.Icon ?? "Icon.ChevronRight";

    /// <summary>The muted text after the title; null when it only repeats what the group's heading says.</summary>
    public string? Detail => PaletteLayout.ShownDetail(Command);

    public bool HasDetail => Detail is not null;

    public bool HasShortcut => Command.Shortcut is { Length: > 0 };

    /// <summary>The tooltip: the whole title, and the detail.</summary>
    public string ToolTip => Detail is { } detail ? $"{Label} ({detail})" : Label;

    /// <summary>What a screen reader says: the group, then the row.</summary>
    public string AccessibleName => Command.Group is { Heading.Length: > 0 } group ? $"{group.Heading}: {ToolTip}" : ToolTip;
}

/// <summary>
/// What the palette lists for the commands, the typed words and the level: the just-opened view (a few rows of some
/// groups), or every matching command under its group's heading.
/// </summary>
public static class PaletteLayout
{
    /// <summary>The row under the just-opened rows that shows every group in full.</summary>
    public const string AllCommandsTitle = "All commands…";

    /// <summary>Its level's name, the placeholder.</summary>
    public const string AllCommandsName = "All commands";

    // Details that are tags for the filter's text, said already by the row's group.
    private static readonly string[] _tags = ["selected", "selection", "side pane", "filter", "view", "scope", "file", "commit", "tab", "comments", "comment", "thread", "window", "check"];

    public static IReadOnlyList<object> Rows(IReadOnlyList<PaletteCommand> commands, string filter, PaletteLevel? level)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(filter);
        var words = Words(filter);
        if (words.Length == 0 && level is null && commands.Any(c => c.Group is { Kind: not PaletteGroupKind.Choices }))
        {
            return JustOpened(commands);
        }

        var rows = new List<object>();
        PaletteGroup? group = null;
        foreach (var command in commands.Where(c => (level?.Group is not { } only || c.Group == only) && words.All(w => Matches(c, w))))
        {
            if (command.Group != group)
            {
                group = command.Group;
                AddHeading(rows, group);
            }

            rows.Add(Entry(command, words));
        }

        return rows;
    }

    internal static string[] Words(string filter) =>
        filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static string? ShownDetail(PaletteCommand command) =>
        command.Detail is not { Length: > 0 } detail
        || _tags.Contains(detail, StringComparer.Ordinal)
        || string.Equals(detail, command.Group?.Subject, StringComparison.Ordinal)
            ? null
            : detail;

    private static List<object> JustOpened(IReadOnlyList<PaletteCommand> commands)
    {
        var rows = new List<object>();
        var hidden = false;
        foreach (var group in commands.GroupBy(c => c.Group))
        {
            var all = group.ToList();
            var quick = all.Where(c => c.QuickRank is not null).OrderBy(c => c.QuickRank).ToList();
            if (group.Key is { Kind: not PaletteGroupKind.Undo })
            {
                quick = [.. quick.Take(PaletteGroup.QuickLimit)];
            }

            var more = quick.Count < all.Count;
            hidden |= more;
            var opener = more ? group.Key?.AllTitle : null;
            if (quick.Count == 0 && opener is null)
            {
                continue;
            }

            AddHeading(rows, group.Key);
            rows.AddRange(quick.Select(c => Entry(c, [])));
            if (opener is not null)
            {
                rows.Add(Entry(Opener(opener, new PaletteLevel(opener.TrimEnd('…'), group.Key), group.Key), []));
            }
        }

        if (hidden)
        {
            rows.Add(Entry(Opener(AllCommandsTitle, new PaletteLevel(AllCommandsName, null), null), []));
        }

        return rows;
    }

    private static PaletteCommand Opener(string title, PaletteLevel level, PaletteGroup? group) =>
        new(title, () => { }) { Opens = level, Group = group, IconKey = "Icon.More" };

    private static void AddHeading(List<object> rows, PaletteGroup? group)
    {
        if (group is { Heading.Length: > 0 })
        {
            rows.Add(new PaletteHeading(group.Heading));
        }
    }

    internal static PaletteEntry Entry(PaletteCommand command, string[] words) =>
        new(command, Segments(command.Label ?? command.Title, words));

    /// <summary><paramref name="text"/> cut into matched and unmatched stretches (ignoring case, overlaps merged).</summary>
    public static IReadOnlyList<PaletteSegment> Segments(string text, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(words);
        var marked = new bool[text.Length];
        foreach (var word in words.Where(w => w.Length > 0))
        {
            for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
            {
                Array.Fill(marked, true, at, word.Length);
            }
        }

        var segments = new List<PaletteSegment>();
        var start = 0;
        for (var i = 1; i <= text.Length; i++)
        {
            if (i == text.Length || marked[i] != marked[start])
            {
                segments.Add(new PaletteSegment(text[start..i], marked[start]));
                start = i;
            }
        }

        return segments;
    }

    private static bool Matches(PaletteCommand command, string word) =>
        Contains(command.Label, word) || Contains(command.Title, word) || Contains(command.Detail, word) || Contains(command.Keywords, word);

    private static bool Contains(string? text, string word) => text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
}
