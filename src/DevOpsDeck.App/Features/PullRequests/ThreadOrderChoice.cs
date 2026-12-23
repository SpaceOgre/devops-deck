using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>One choice of the Comments tab's order drop-down.</summary>
/// <param name="Order">The order.</param>
/// <param name="Label">Its name in the drop-down: "Newest first", "Oldest first".</param>
public sealed record ThreadOrderChoice(ThreadOrder Order, string Label)
{
    /// <summary>Both choices, newest first (the default) first.</summary>
    public static IReadOnlyList<ThreadOrderChoice> All { get; } =
        [new(ThreadOrder.NewestFirst, "Newest first"), new(ThreadOrder.OldestFirst, "Oldest first")];

    /// <summary>The choice of <paramref name="order"/>.</summary>
    public static ThreadOrderChoice Of(ThreadOrder order) => All.Single(c => c.Order == order);

    public override string ToString() => Label;
}
