namespace DevOpsDeck.Phone;

/// <summary>Whose a finger's movement is, over something that may be moved sideways on a page that scrolls up and down.</summary>
public enum DragWay
{
    /// <summary>It has not moved far enough to tell: nothing scrolls yet.</summary>
    Unknown,

    /// <summary>It moves what is under it sideways, until it is lifted.</summary>
    Sideways,

    /// <summary>It is the page's.</summary>
    Page,
}

/// <summary>
/// Decides it once for one finger. A thumb seldom goes exactly sideways: it starts a little up or down and moves in an
/// arc, so a movement that is mostly sideways is enough, and it is looked at only when it has come some way.
/// </summary>
public sealed class DragRule
{
    /// <summary>How far the finger comes before the way it goes is looked at, further than a tap may tremble.</summary>
    public const double Decide = 9;

    /// <summary>Sideways when the movement across is at least this part of the movement up or down: within 59 degrees of level.</summary>
    public const double Level = 0.6;

    public DragWay Way { get; private set; }

    /// <summary>The finger is <paramref name="x"/> and <paramref name="y"/> from where it came down.</summary>
    /// <param name="x">To the right.</param>
    /// <param name="y">Downwards.</param>
    /// <param name="canGoRight">The finger moving right would move something: there is text to the left.</param>
    /// <param name="canGoLeft">The finger moving left would move something: there is text to the right.</param>
    public DragWay Moved(double x, double y, bool canGoRight, bool canGoLeft)
    {
        if (Way != DragWay.Unknown)
        {
            return Way;
        }

        // Nothing to move sideways: the page is not kept waiting.
        if (!canGoRight && !canGoLeft)
        {
            return Way = DragWay.Page;
        }

        if ((x * x) + (y * y) < Decide * Decide)
        {
            return Way;
        }

        var can = x > 0 ? canGoRight : canGoLeft;
        return Way = can && Math.Abs(x) >= Level * Math.Abs(y) ? DragWay.Sideways : DragWay.Page;
    }
}
