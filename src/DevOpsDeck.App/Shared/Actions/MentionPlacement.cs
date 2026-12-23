using Avalonia;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>Where the suggestion list goes: its top left corner and the most height it may take.</summary>
public readonly record struct ListPlacement(double X, double Y, double MaxHeight, bool Above);

public static class MentionPlacement
{
    /// <summary>
    /// Under the line of the <paramref name="anchor"/> (the <c>@</c>), or above it when the list does not fit below and
    /// there is more room above; always inside <paramref name="window"/>.
    /// </summary>
    public static ListPlacement Place(Rect anchor, Size list, Size window, double gap)
    {
        var x = Math.Max(gap, Math.Min(anchor.X, window.Width - list.Width - gap));
        var below = window.Height - anchor.Bottom - (2 * gap);
        var above = anchor.Top - (2 * gap);
        var up = list.Height > below && above > below;
        var room = Math.Max(0, up ? above : below);
        var height = Math.Min(list.Height, room);
        return new ListPlacement(x, up ? anchor.Top - gap - height : anchor.Bottom + gap, room, up);
    }
}
