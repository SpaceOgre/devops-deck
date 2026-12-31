using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>The drawn hand: the bitmap's size and hot spot at each scaling of Windows, and what is in it.</summary>
public class HandCursorTests
{
    [Test]
    public async Task The_hand_is_drawn_at_the_windows_scaling_with_its_hot_spot_in_the_palm()
    {
        var problems = await HeadlessApp.RunAsync(() =>
        {
            var found = new List<string>();
            foreach (var (scaling, side) in new[] { (1.0, 32), (1.25, 40), (1.5, 48), (2.0, 64) })
            {
                using var drawn = HandCursor.Draw(Application.Current!, scaling);
                var (size, spot) = HandCursor.Measure(32, scaling);
                if (drawn.PixelSize != new PixelSize(side, side) || size != drawn.PixelSize || spot != new PixelPoint(side / 2, side / 2))
                {
                    found.Add($"{scaling}: {drawn.PixelSize} pixels, hot spot {spot}");
                }

                var pixels = Pixels(drawn);
                var palm = pixels[(spot.Y * side) + spot.X];
                var corner = pixels[0];
                var edges = pixels.Count(p => p is { A: > 200, R: < 60 });
                if (palm is not { A: 255, R: > 200 } || corner.A != 0 || edges < side)
                {
                    found.Add($"{scaling}: palm {palm}, corner {corner}, {edges} dark pixels");
                }

                // As wide as Windows' own hand for a link, 17 of 32, so it does not look out of place among its cursors.
                var columns = Enumerable.Range(0, side).Where(x => Enumerable.Range(0, side).Any(y => pixels[(y * side) + x].A > 128)).ToList();
                var width = (columns[^1] - columns[0] + 1) / scaling;
                if (width is < 16 or > 18.5)
                {
                    found.Add($"{scaling}: {width} wide");
                }
            }

            return Task.FromResult(found);
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_cursor_is_made_of_it()
    {
        var name = await HeadlessApp.RunAsync(() =>
        {
            using var cursor = HandCursor.Create(Application.Current!, 1.5);
            return Task.FromResult(cursor.ToString());
        });

        await Assert.That(name).IsEqualTo(HandCursors.Shown);
    }

    // As the cursor is made: through a PNG, whose pixels can be read.
    private static (byte B, byte G, byte R, byte A)[] Pixels(RenderTargetBitmap drawn)
    {
        using var png = new MemoryStream();
        drawn.Save(png, PngBitmapEncoderOptions.Default);
        png.Position = 0;
        using var bitmap = new Bitmap(png);
        var (width, height) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        using var copy = new WriteableBitmap(bitmap.PixelSize, new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Unpremul);
        using var frame = copy.Lock();
        bitmap.CopyPixels(frame);
        var found = new (byte, byte, byte, byte)[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var at = frame.Address + (y * frame.RowBytes) + (x * 4);
                found[(y * width) + x] = (
                    System.Runtime.InteropServices.Marshal.ReadByte(at, 0),
                    System.Runtime.InteropServices.Marshal.ReadByte(at, 1),
                    System.Runtime.InteropServices.Marshal.ReadByte(at, 2),
                    System.Runtime.InteropServices.Marshal.ReadByte(at, 3));
            }
        }

        return found;
    }
}
