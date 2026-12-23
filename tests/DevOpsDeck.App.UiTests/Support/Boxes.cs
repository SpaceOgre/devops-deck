using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>Where controls are, relative to the window or view a layout test lays out.</summary>
internal static class Boxes
{
    /// <summary>The control's bounds; it must be in the tree under <paramref name="root"/>.</summary>
    public static Rect Of(Visual visual, Visual root) =>
        visual.TranslatePoint(default, root) is { } origin
            ? new Rect(origin, visual.Bounds.Size)
            : throw new InvalidOperationException($"{visual.GetType().Name} {visual.Name} is not in the tree under {root.GetType().Name}.");

    /// <summary>The control's bounds, or an empty box for one not in the tree.</summary>
    public static Rect OrEmpty(Visual visual, Visual root) =>
        visual.TranslatePoint(default, root) is { } origin ? new Rect(origin, visual.Bounds.Size) : default;

    /// <summary>
    /// Where the control draws: its bounds cut by every ancestor that clips; empty when hidden. With
    /// <paramref name="ownClip"/> also by the control's own <c>Clip</c>: <c>PriorityRowPanel</c> clips a part to its slot
    /// (a dropped one with a fixed size of its own to nothing). Without it a control with one gives a box too large, never
    /// one too small that would hide an overlap.
    /// </summary>
    public static Rect Visible(Control control, Visual root, bool ownClip = false)
    {
        if (!control.IsEffectivelyVisible)
        {
            return default;
        }

        var origin = control.TranslatePoint(default, root)!.Value;
        var rect = new Rect(origin, control.Bounds.Size);
        if (ownClip && control.Clip is { } clip)
        {
            rect = rect.Intersect(clip.Bounds.Translate(origin));
        }

        for (var parent = control.GetVisualParent(); parent is not null && parent != root; parent = parent.GetVisualParent())
        {
            if (parent.ClipToBounds)
            {
                rect = rect.Intersect(new Rect(parent.TranslatePoint(default, root)!.Value, parent.Bounds.Size));
            }
        }

        return rect;
    }
}
