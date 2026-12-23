namespace DevOpsDeck.App.Shared.Actions;

/// <summary>Whether an action applies now, and if not, why (shown next to the disabled button).</summary>
/// <param name="CanRun">Whether the action can run.</param>
/// <param name="Reason">Why not, in one sentence; null when it can.</param>
public sealed record ActionAvailability(bool CanRun, string? Reason)
{
    public static ActionAvailability Available { get; } = new(true, null);

    public static ActionAvailability Unavailable(string reason) => new(false, reason);
}
