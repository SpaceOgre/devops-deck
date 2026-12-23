using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The scroll places a move to the main area cost: a wider pane's content is shorter, so the end of it may lie above the
/// place it was scrolled to. Going back gives those panes their place again, and no other: what the user scrolled or opened
/// since the move stays as they left it.
/// </summary>
internal sealed class ScrollPlaces
{
    private readonly List<Place> _places;

    /// <summary>Remembers the places under <paramref name="root"/>, just before the move.</summary>
    public ScrollPlaces(Visual root)
    {
        _places = [.. root.GetVisualDescendants().OfType<ScrollViewer>().Select(v => new Place(v))];

        // Once the move is laid out and the keyboard focus has moved (both at Loaded or before).
        Dispatcher.UIThread.Post(() => _places.ForEach(p => p.Settle()), DispatcherPriority.Background);
    }

    /// <summary>Called when going back, before it is laid out: puts back the places the move cost, once it is.</summary>
    public void Restore()
    {
        var lost = _places.Where(p => p.IsLost).ToList();
        Dispatcher.UIThread.Post(() => lost.ForEach(p => p.Viewer.Offset = p.Before), DispatcherPriority.Loaded);
    }

    private sealed class Place(ScrollViewer viewer)
    {
        private (Vector Offset, Size Extent, double Width)? _settled;

        public ScrollViewer Viewer { get; } = viewer;

        public Vector Before { get; } = viewer.Offset;

        public void Settle() => _settled = (Viewer.Offset, Viewer.Extent, Viewer.Viewport.Width);

        // The move changed it and nothing has since. Another extent at the same width is other content (another file).
        public bool IsLost => _settled is not { } settled
            || (settled.Offset != Before && Viewer.Offset == settled.Offset
                && (Viewer.Viewport.Width != settled.Width || Viewer.Extent == settled.Extent));
    }
}
