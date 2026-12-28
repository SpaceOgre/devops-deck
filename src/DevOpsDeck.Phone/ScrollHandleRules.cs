namespace DevOpsDeck.Phone;

/// <summary>When a page has a scroll handle, and where a drag of it leads.</summary>
public static class ScrollHandleRules
{
    /// <summary>A page longer than this many screens has one.</summary>
    public const double Screens = 3;

    /// <summary>How long it stays after the last movement.</summary>
    public static readonly TimeSpan Linger = TimeSpan.FromSeconds(1.5);

    /// <summary>A lower page than this has no way for it to go: with the keyboard up and the phone on its side.</summary>
    public const double Room = 168;

    public static bool HasRoom(double viewport) => viewport >= Room;

    public static bool IsLongEnough(double extent, double viewport) => viewport > 0 && extent > Screens * viewport;

    /// <summary>How far down the page is, from 0 to 1.</summary>
    public static double Fraction(double offset, double extent, double viewport) =>
        extent > viewport ? Math.Clamp(offset / (extent - viewport), 0, 1) : 0;
}

/// <summary>
/// A drag from where the handle was taken. The top of its way is the page's beginning and the bottom its end, and where
/// it was taken is where the page was then: nothing jumps, also when the page grew as it was taken.
/// </summary>
/// <param name="From">The handle's place when it was taken, from 0 to 1.</param>
/// <param name="Offset">How far the page was scrolled then.</param>
public readonly record struct HandleDrag(double From, double Offset)
{
    /// <param name="fraction">The handle's place now, from 0 to 1.</param>
    /// <param name="max">The most the page can be scrolled now.</param>
    public double OffsetAt(double fraction, double max)
    {
        if (fraction <= 0)
        {
            return 0;
        }

        if (fraction >= 1)
        {
            return Math.Max(0, max);
        }

        var start = Math.Clamp(Offset, 0, Math.Max(0, max));
        return fraction < From ? start * fraction / From : start + ((fraction - From) / (1 - From) * (max - start));
    }
}
