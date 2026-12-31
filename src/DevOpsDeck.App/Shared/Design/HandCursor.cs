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
    // "cursor-hand-grab" of VMware's Clarity icons, under the MIT licence (THIRD-PARTY-NOTICES.md), in its box of 36 by 36:
    // the whole hand, and what is inside its line, which leaves the line and the gaps between the fingers.
    private const string Outside =
        "M28.09,9.74a4,4,0,0,0-1.16.19c-.19-1.24-1.55-2.18-3.27-2.18A4,4,0,0,0,22.13,8,3.37,3.37,0,0,0,19,6.3a3.45,3.45,0,0,0-2.87,1.32,"
        + "3.65,3.65,0,0,0-1.89-.51A3.05,3.05,0,0,0,11,9.89v.91c-1.06.4-4.11,1.8-4.91,4.84s.34,8,2.69,11.78a25.21,25.21,0,0,0,5.9,6.41"
        + ".9.9,0,0,0,.53.17H25.55a.92.92,0,0,0,.55-.19,13.13,13.13,0,0,0,3.75-6.13A25.8,25.8,0,0,0,31.41,18v-5.5A3.08,3.08,0,0,0,28.09,9.74Z";

    private const string Inside =
        "M29.61,18a24,24,0,0,1-1.47,9.15A12.46,12.46,0,0,1,25.2,32.2H15.47a23.75,23.75,0,0,1-5.2-5.72c-2.37-3.86-3-8.23-2.48-10.39"
        + "A5.7,5.7,0,0,1,11,12.76v7.65a.9.9,0,0,0,1.8,0V9.89c0-.47.59-1,1.46-1s1.49.52,1.49,1v5.72h1.8V8.81c0-.28.58-.71,1.46-.71"
        + "s1.53.48,1.53.75v6.89h1.8V10l.17-.12a2.1,2.1,0,0,1,1.18-.32c.93,0,1.5.44,1.5.68l0,6.5H27V11.87a1.91,1.91,0,0,1,1.12-.33"
        + "c.86,0,1.52.51,1.52.94Z";

    // Makes the hand 17 wide, as Windows' own link hand is, and its line about 1; the hand's middle is the middle of the cursor.
    private const double Zoom = 0.68;
    private static readonly Point _palm = new(18.65, 20);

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
        var (pixels, _) = Measure(size, scaling);
        var bitmap = new RenderTargetBitmap(pixels, new Vector(96 * scaling, 96 * scaling));
        using var context = bitmap.CreateDrawingContext();
        using var placed = context.PushTransform(
            Matrix.CreateTranslation(-_palm.X, -_palm.Y) * Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(size / 2, size / 2));
        context.DrawGeometry(edge, null, Geometry.Parse(Outside));
        context.DrawGeometry(fill, null, Geometry.Parse(Inside));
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
