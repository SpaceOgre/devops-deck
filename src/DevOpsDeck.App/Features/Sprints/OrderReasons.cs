using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>Why the order cannot be changed, in the Backlog view and in the plan, on every level.</summary>
internal static class OrderReasons
{
    public const string SelectStoryReason = "Select an item to move it.";

    public const string ChildReason = "Items under another one are not moved on their own: they stay under it, by id.";

    public const string OrderNotReadReason = "The backlog has not been read on this connection yet.";

    public const string FilterReason = "A filter hides items: clear it to change the order.";

    public const string MineReason = "Mine hides items: choose Everyone to change the order.";

    public const string FormReason = "Finish or close the new item first.";

    public const string CutReason = "The list stopped at its cap, so not every item is known: change the order in Azure DevOps.";

    public const string NoOrderFieldReason = "The team's backlog configuration names no order field.";

    public const string UnplacedReason = "Items not placed yet are listed by id: move it up, or to the top or bottom, to give it a place.";

    public const string AskedReason = "Answer the question about its place first.";

    public const string DroppedByGoneReason = "The item it was dropped by is no longer there, so nothing was moved.";

    public const string DraggedGoneReason = "The dragged item is no longer there, so nothing was moved.";

    /// <summary>
    /// Why the order cannot be changed in a list as it is shown, here and in the plan, or null: stories hidden by the
    /// filter's <paramref name="text"/> or by Mine, a list that stopped at its cap, or a backlog without an order field.
    /// </summary>
    public static string? OffReason(string? text, SprintsScope scope, bool mayHaveMore, TeamBacklog? backlog) =>
        !string.IsNullOrWhiteSpace(text) ? FilterReason
        : scope == SprintsScope.Mine ? MineReason
        : mayHaveMore ? CutReason
        : backlog is not null && !LoadWorkItems.IsPlainReferenceName(backlog.OrderField) ? NoOrderFieldReason
        : null;
}
