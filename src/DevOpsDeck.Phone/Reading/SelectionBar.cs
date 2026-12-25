namespace DevOpsDeck.Phone.Reading;

/// <summary>Where the bar of a selection is, and how fast a text scrolls while a handle is held at its edge.</summary>
public static class SelectionBar
{
    /// <summary>
    /// The bar's top: under the selection and its handles, above it when there is no room, and at the bottom of what is in sight
    /// when the selection fills it. Where that is on the last handle, it is in the middle.
    /// </summary>
    /// <param name="start">The top of the selection's first line.</param>
    /// <param name="end">The bottom of its last line.</param>
    /// <param name="handle">How high a handle is, which hangs under its line.</param>
    /// <param name="bar">How high the bar is.</param>
    /// <param name="gap">What stays free around it.</param>
    /// <param name="top">Where what is in sight begins.</param>
    /// <param name="bottom">Where it ends.</param>
    public static double Top(double start, double end, double handle, double bar, double gap, double top, double bottom)
    {
        var under = end + handle + gap;
        if (end >= top && under + bar + gap <= bottom)
        {
            return under;
        }

        var above = start - gap - bar;
        if (start <= bottom && above >= top + gap)
        {
            return above;
        }

        var low = bottom - gap - bar;
        return Math.Max(top, end <= bottom && end + handle > low ? (top + bottom - bar) / 2 : low);
    }

    /// <summary>The bar's left side: its middle under <paramref name="middle"/>, as far as the screen lets it.</summary>
    public static double Left(double middle, double bar, double gap, double width) =>
        Math.Max(gap, Math.Min(middle - (bar / 2), width - gap - bar));

    /// <summary>How far a second scrolls while the finger is at <paramref name="finger"/>: up is negative, faster nearer the edge, none in the middle.</summary>
    public static double Speed(double finger, double top, double bottom, double edge, double fastest)
    {
        // In a low window the two edges leave a middle that rests.
        edge = Math.Min(edge, (bottom - top) / 3);
        return edge <= 0 ? 0
            : finger < top + edge ? -fastest * Math.Min(1, (top + edge - finger) / edge)
            : finger > bottom - edge ? fastest * Math.Min(1, (finger - bottom + edge) / edge)
            : 0;
    }
}
