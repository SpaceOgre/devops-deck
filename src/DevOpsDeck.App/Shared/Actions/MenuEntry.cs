using System.Windows.Input;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// One line of a button's menu (<c>ActionMenuButton</c>, a pane's More): what it does, its key, and when it cannot be done
/// why. Without a <see cref="Command"/> it only says something (who set auto-complete). Made anew from the view model
/// whenever the menu may have changed; whether it can run is asked when the menu opens.
/// </summary>
/// <param name="Text">What it says: the action's button text, a state's name.</param>
/// <param name="Command">What it does; null: a line to read.</param>
public sealed record MenuEntry(string Text, ICommand? Command = null)
{
    /// <summary>The action name every slice gives Open in browser: always the last line of More.</summary>
    public const string OpenAction = "open";

    private readonly BoundAction? _bound;
    private readonly string? _reason;

    private MenuEntry(BoundAction bound)
        : this(bound.Action.Label, bound.Command)
    {
        _bound = bound;
        Name = bound.Action.Name;
        Keys = bound.Action.Shortcut;
        Icon = bound.Action.Icon;
    }

    /// <summary>The action's name (<c>approve</c>); null for a line that is no action of its own.</summary>
    public string? Name { get; init; }

    /// <summary>The key that does the same while the menu is closed.</summary>
    public string? Keys { get; init; }

    /// <summary>An icon's key in <c>Icons.axaml</c>; <see cref="Status"/> and <see cref="Colour"/> come before it.</summary>
    public string? Icon { get; init; }

    /// <summary>A status icon before the text, in its colour: a vote's.</summary>
    public StatusKind? Status { get; init; }

    /// <summary>A dot in a colour from data before the text: a work item state's.</summary>
    public HexColour? Colour { get; init; }

    /// <summary>A muted line under the text that says more of it: which jobs run again.</summary>
    public string? Note { get; init; }

    /// <summary>What is chosen now (my vote, the item's state): ticked, and off.</summary>
    public bool IsCurrent { get; init; }

    /// <summary>A line is drawn above it.</summary>
    public bool StartsGroup { get; init; }

    /// <summary>Why it cannot be done now; shown under it.</summary>
    public string? Reason
    {
        get => _reason ?? _bound?.UnavailableReason;
        init => _reason = value;
    }

    /// <summary>What the command is given: the button's own parameter when the line stands for a button.</summary>
    public object? Parameter { get; init; }

    /// <summary>Off whatever the command says: the view turned its button off.</summary>
    public bool IsOff { get; init; }

    /// <summary>Whether choosing it does something now.</summary>
    public bool CanRun => !IsOff && !IsCurrent && Command?.CanExecute(Parameter) == true;

    /// <summary>Does it, when it can be done now.</summary>
    public void Run()
    {
        if (CanRun)
        {
            Command!.Execute(Parameter);
        }
    }

    /// <summary>The line of an action on the selection: its label, key, icon, and its reason while it is off.</summary>
    public static MenuEntry For(BoundAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new MenuEntry(action);
    }

    /// <summary>
    /// What More holds, in the order it has on every pane: what did not fit in the row, the pane's own lines, then Copy id,
    /// Copy link, and Open in browser last.
    /// </summary>
    /// <param name="overflow">The row's actions that did not fit, in the row's order.</param>
    /// <param name="own">The pane's own lines, in any order.</param>
    public static IReadOnlyList<MenuEntry> More(IEnumerable<MenuEntry> overflow, IEnumerable<MenuEntry> own)
    {
        ArgumentNullException.ThrowIfNull(overflow);
        ArgumentNullException.ThrowIfNull(own);
        var entries = new List<MenuEntry>();
        var ranked = own.OrderBy(Rank).ToList();
        foreach (var group in new[] { [.. overflow], ranked.Where(e => Rank(e) == 0).ToList(), [.. ranked.Where(e => Rank(e) > 0)] })
        {
            entries.AddRange(group.Select((entry, i) => i == 0 ? entry with { StartsGroup = entries.Count > 0 } : entry));
        }

        return entries;
    }

    /// <summary>
    /// What buttons say in More, one after the other: a button with several lines (a menu of its own) has a rule above and
    /// below them, so they do not run together with the others.
    /// </summary>
    public static IEnumerable<MenuEntry> Join(IEnumerable<IReadOnlyList<MenuEntry>> buttons)
    {
        ArgumentNullException.ThrowIfNull(buttons);
        var afterMenu = false;
        foreach (var lines in buttons)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                yield return i == 0 && (afterMenu || lines.Count > 1) ? lines[i] with { StartsGroup = true } : lines[i];
            }

            afterMenu = lines.Count > 1;
        }
    }

    private static int Rank(MenuEntry entry) => entry.Name switch
    {
        CopyActions.IdName => 1,
        CopyActions.LinkName => 2,
        OpenAction => 3,
        _ => 0,
    };
}
