using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// What one item is, read cheaply by id for a result row (the command palette): a running list's row when one holds it
/// (no request), else the kind's one read by id. A slice gives it through its kind's <c>ItemKindDefinition.Peek</c>; a
/// read that fails throws the client's <c>AdoApiException</c> (not found, no access), which the caller shows quietly.
/// </summary>
/// <param name="Label">What the item is, as people write it: <c>Task 4150</c>, <c>!4760</c>, <c>Run 9132</c>.</param>
/// <param name="Title">Its title (a run: its pipeline's name and run name).</param>
/// <param name="IconKey">Its icon (a work item's type icon).</param>
/// <param name="IconColour">The icon's colour from data (a work item's type), or null.</param>
/// <param name="State">Its state as written (<c>Active</c>, <c>Completed</c>, <c>Failed</c>), or null.</param>
/// <param name="Status">The state's status colour.</param>
/// <param name="WebUrl">Its web page, for the browser gesture; null when it cannot be built.</param>
public sealed record ItemPeek(
    string Label,
    string Title,
    string IconKey,
    HexColour? IconColour,
    string? State,
    StatusKind Status,
    Uri? WebUrl)
{
    /// <summary>The name of the project it is in when that is not the one it was read in; else null.</summary>
    public string? OtherProject { get; init; }
}
