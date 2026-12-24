namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The time that passed while the computer was awake, for who looks at the clock often: a longer time between two looks was
/// sleep, or a computer too busy to judge anything by.
/// </summary>
/// <param name="now">The clock now, in milliseconds.</param>
internal sealed class AwakeTime(long now)
{
    private const long Longest = 1000;

    private long _last = now;

    public TimeSpan Passed { get; private set; }

    /// <summary>One look; gives <see cref="Passed"/>.</summary>
    public TimeSpan Look(long now)
    {
        Passed += TimeSpan.FromMilliseconds(Math.Min(now - _last, Longest));
        _last = now;
        return Passed;
    }
}
