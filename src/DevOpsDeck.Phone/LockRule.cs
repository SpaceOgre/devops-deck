namespace DevOpsDeck.Phone;

/// <summary>What the phone says at one moment, for the lock. All of it is counted from the phone's own start: no changed date moves it.</summary>
/// <param name="SinceBoot">Since the phone started, with the time it slept.</param>
/// <param name="Asleep">How much of that it slept, which it does only with the screen off.</param>
/// <param name="LastKnown">When someone last gave the phone a finger, a face or its PIN, for whatever; null when it does not say.</param>
/// <param name="IsClosed">The screen is off, or the phone's own lock is on it.</param>
public sealed record PhoneMoment(TimeSpan SinceBoot, TimeSpan Asleep, TimeSpan? LastKnown, bool IsClosed);

/// <summary>Whether the app asks who it is when it is on screen again. What is not known asks.</summary>
public static class LockRule
{
    /// <summary>Away for longer than this, it asks.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(1);

    // The two clocks are read one after the other.
    private static readonly TimeSpan _noSleep = TimeSpan.FromMilliseconds(100);

    public static bool Asks(PhoneMoment? left, PhoneMoment? back)
    {
        if (left is not { IsClosed: false, LastKnown: { } knownThen } || back is not { IsClosed: false, LastKnown: { } knownNow })
        {
            return true;
        }

        // Locked and opened again meanwhile: the phone knows someone since then, or it slept.
        var wasLocked = knownNow != knownThen || back.Asleep - left.Asleep > _noSleep;
        var away = back.SinceBoot - left.SinceBoot;
        return wasLocked || away < TimeSpan.Zero || away > Wait;
    }
}
