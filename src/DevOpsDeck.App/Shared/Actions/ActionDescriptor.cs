namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// How a write goes through <see cref="ActionPipeline"/>. Every write goes through it either way: the request built by the
/// client's builder, logged by its fixed name, a failure reported in words.
/// </summary>
public enum ActionKind
{
    /// <summary>Asked first: the dialog shows exactly what will be sent and nothing is sent before Confirm. The default.</summary>
    Confirmed,

    /// <summary>
    /// Sends nothing to Azure DevOps (Copy, Open in browser): run at once. Only <c>ActionRequest.Copy</c> and
    /// <c>OpenInBrowser</c> build it.
    /// </summary>
    Local,

    /// <summary>
    /// Sent at once, its result in the toast with Undo (the opposite action, through the pipeline too). Only for a write
    /// the same person undoes in one step that affects nothing else: no run started or cancelled, no merge, no
    /// notification to others beyond the item's own feed. Only the names in
    /// <see cref="DirectActions.Names"/> may be direct, so a new one is a decision made in review.
    /// </summary>
    Direct,
}

/// <summary>
/// One action a slice offers on its selected row, named once: <c>--action</c>, the palette, the keyboard and the
/// detail pane's button (<c>ActionButton</c>) all read it. A slice keeps them in one list (<c>PullRequestActions</c>).
/// </summary>
/// <param name="Name">The name <c>StartAction</c>, the palette and <c>--action</c> use: <c>approve</c>.</param>
/// <param name="Title">The palette entry: <c>Pull request: approve</c>.</param>
/// <param name="Label">The button text: <c>Approve</c>.</param>
/// <param name="Shortcut">The key, as a key hint shows it: <c>A</c>, <c>Shift+C</c>.</param>
public sealed record ActionDescriptor(string Name, string Title, string Label, string Shortcut)
{
    /// <summary>The tooltip's wording when it differs from <see cref="Label"/>: <c>Open in the browser</c>.</summary>
    public string? ToolTipLabel { get; init; }

    /// <summary>The keys the tooltip names when more than <see cref="Shortcut"/> work.</summary>
    public string? ToolTipKeys { get; init; }

    /// <summary>The button's tooltip: <c>Approve (A)</c>; the label alone for an action without a key (Deploy…).</summary>
    public string ToolTip => (ToolTipKeys ?? Shortcut) is { Length: > 0 } keys ? $"{ToolTipLabel ?? Label} ({keys})" : ToolTipLabel ?? Label;

    /// <summary>Asked first (the default) or sent at once with an Undo; the request it builds has the same kind.</summary>
    public ActionKind Kind { get; init; }

    /// <summary>The action's one icon, a key in <c>Icons.axaml</c>, wherever it shows with one; null: its group's.</summary>
    public string? Icon { get; init; }

    /// <summary>
    /// Above 0: one of its kind's main actions, offered when the palette has just opened, in this order. 0: under "All
    /// actions".
    /// </summary>
    public int Main { get; init; }

    /// <summary>Whether <paramref name="name"/> names this action (case-insensitive).</summary>
    public bool Is(string? name) => string.Equals(name, Name, StringComparison.OrdinalIgnoreCase);
}
