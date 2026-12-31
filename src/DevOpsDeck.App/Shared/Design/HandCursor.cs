using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// The hand that holds a dragged row. Neither Windows nor Avalonia has a grabbing hand, so it is drawn into a bitmap, once
/// per window scaling, when a drag first needs it (nothing is made at start-up).
/// <para>
/// The bitmap is <c>Size.CursorHand</c> times the scaling in pixels: Avalonia's Windows backend makes the cursor from the
/// bitmap's pixels as they are (<c>Win32Icon</c>, <c>CreateIconIndirect</c>), with the hot spot in pixels. On macOS it
/// would take one pixel for one point, twice too large on a Retina screen, and there <see cref="StandardCursorType.DragMove"/>
/// is the system's own hand: no bitmap is made.
/// </para>
/// </summary>
public static class HandCursor
{
    // The hand in a box of 24 by 24: the silhouette, and the lines between the fingers.
    private const string Silhouette =
        "M2 14a2 2 0 0 1 4 0V9a2 2 0 0 1 4 0V8a2 2 0 0 1 4 0V9a2 2 0 0 1 4 0V11a2 2 0 0 1 4 0v3a8 8 0 0 1-8 8h-4a8 8 0 0 1-8-8z";

    private const string Fingers = "M10 9v2.2M14 9v2.2M18 11v1.4M6 14v1";
    private const double LineWidth = 1.5;

    // The box of 24 is drawn 30 wide and placed so that the hand's middle, (12, 14), is the middle of the cursor.
    private const double Zoom = 30.0 / 24;
    private static readonly Point _palm = new(12, 14);

    /// <summary>The bitmap's side in pixels and the hot spot in the palm, for a window's scaling.</summary>
    public static (PixelSize Size, PixelPoint HotSpot) Measure(double size, double scaling)
    {
        var side = (int)Math.Round(size * scaling, MidpointRounding.AwayFromZero);
        return (new PixelSize(side, side), new PixelPoint(side / 2, side / 2));
    }

    /// <summary>The hand drawn at a window's scaling: white with a dark edge (tokens <c>Cursor.Hand.*</c>).</summary>
    public static RenderTargetBitmap Draw(IResourceHost resources, double scaling)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var size = Token<double>(resources, "Size.CursorHand");
        var fill = new SolidColorBrush(Token<Color>(resources, "Cursor.Hand.Fill"));
        var edge = new SolidColorBrush(Token<Color>(resources, "Cursor.Hand.Edge"));
        var pen = new Pen(edge, LineWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var (pixels, _) = Measure(size, scaling);
        var bitmap = new RenderTargetBitmap(pixels, new Vector(96 * scaling, 96 * scaling));
        using var context = bitmap.CreateDrawingContext();
        using var placed = context.PushTransform(
            Matrix.CreateTranslation(-_palm.X, -_palm.Y) * Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(size / 2, size / 2));
        context.DrawGeometry(fill, pen, Geometry.Parse(Silhouette));
        context.DrawGeometry(null, pen, Geometry.Parse(Fingers));
        return bitmap;
    }

    /// <summary>A cursor of the hand, the caller's to dispose.</summary>
    public static Cursor Create(IResourceHost resources, double scaling)
    {
        if (OperatingSystem.IsMacOS())
        {
            return new Cursor(StandardCursorType.DragMove);
        }

        try
        {
            using var drawn = Draw(resources, scaling);

            // Through a PNG: a render target's pixels cannot be read, and the cursor is made of pixels.
            using var png = new MemoryStream();
            drawn.Save(png, PngBitmapEncoderOptions.Default);
            png.Position = 0;
            using var bitmap = new Bitmap(png);
            return new Cursor(bitmap, Measure(Token<double>(resources, "Size.CursorHand"), scaling).HotSpot);
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            // A drag goes on without the drawing.
            return new Cursor(StandardCursorType.SizeAll);
        }
    }

    private static T Token<T>(IResourceHost resources, string key) =>
        resources.TryFindResource(key, out var value) && value is T found
            ? found
            : throw new InvalidOperationException($"The resource {key} is missing.");
}
