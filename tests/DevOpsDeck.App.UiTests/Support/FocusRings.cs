using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>Where a focused control's ring is drawn, and what cuts it.</summary>
internal static class FocusRings
{
    /// <summary>
    /// The ancestor that clips the element's focus ring (its <c>PART_FocusRing</c>, which stands outside the element), or
    /// the window when the ring is drawn past its edge, else null. Null too for an element with no ring shown.
    /// </summary>
    public static Visual? Clipper(Window window, Control element)
    {
        var ring = element.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "PART_FocusRing" && b.IsVisible);
        if (ring is null || ring.TranslatePoint(default, window) is not { } at)
        {
            return null;
        }

        var bounds = new Rect(at, ring.Bounds.Size);
        return ring.GetVisualAncestors().TakeWhile(a => a != window).FirstOrDefault(a =>
            a.ClipToBounds && a.TranslatePoint(default, window) is { } origin && !new Rect(origin, a.Bounds.Size).Contains(bounds))
            ?? (new Rect(window.Bounds.Size).Contains(bounds) ? null : window);
    }
}
