namespace DevOpsDeck.App.Shared.Actions;

/// <summary>Whether an action applies now, and if not, why (shown next to the disabled button).</summary>
public closed record ActionAvailability
{
    public static ActionAvailability Available { get; } = new Allowed();

    public static ActionAvailability Unavailable(string reason) => new Refused(reason);

    /// <summary>Whether the action can run.</summary>
    public bool CanRun => this is Allowed;

    /// <summary>Why not, in one sentence; null when it can.</summary>
    public string? Reason => this is Refused refused ? refused.Why : null;

    /// <summary>It can run.</summary>
    public sealed record Allowed : ActionAvailability;

    /// <summary>It cannot, and why.</summary>
    public sealed record Refused(string Why) : ActionAvailability;
}
