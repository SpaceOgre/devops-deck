using SkiaSharp;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>
/// An image as it is meant to be seen. A photo taken with the phone on its side is stored lying and says so in a number;
/// a browser turns it by that, and the app's own decoder does not.
/// </summary>
public static class UprightPicture
{
    // More than a preview is wide on any screen; a photo is turned at no more than this.
    private const int MaxSide = 2400;

    /// <summary>Its content to decode: as it is when it stands upright, else turned (a PNG, at most <see cref="MaxSide"/> long).</summary>
    public static Stream Of(TextImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return (image.Orientation > 1 ? Turned(image) : null) ?? new MemoryStream(image.Content.ToArray(), writable: false);
    }

    private static MemoryStream? Turned(TextImage image)
    {
        using var data = SKData.CreateCopy(image.Content.Span);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return null;
        }

        // The codec itself makes it smaller where it can (a JPEG by half, a quarter, an eighth), so a large one is never whole in memory.
        var side = Math.Max(codec.Info.Width, codec.Info.Height);
        var size = codec.GetScaledDimensions(Math.Min(1f, (float)MaxSide / side));
        using var lying = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(lying.Info, lying.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            return null;
        }

        var (width, height) = (lying.Width, lying.Height);
        var isAcross = image.Orientation >= 5;
        using var upright = new SKBitmap(new SKImageInfo(isAcross ? height : width, isAcross ? width : height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(upright))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.SetMatrix(Matrix(image.Orientation, width, height));
            canvas.DrawBitmap(lying, 0, 0);
        }

        var png = new MemoryStream();
        upright.Encode(png, SKEncodedImageFormat.Png, 100);
        png.Position = 0;
        return png;
    }

    // Where a point of the stored picture stands in the upright one, for EXIF's 2 to 8.
    private static SKMatrix Matrix(int orientation, float width, float height) => orientation switch
    {
        2 => new(-1, 0, width, 0, 1, 0, 0, 0, 1),
        3 => new(-1, 0, width, 0, -1, height, 0, 0, 1),
        4 => new(1, 0, 0, 0, -1, height, 0, 0, 1),
        5 => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        6 => new(0, -1, height, 1, 0, 0, 0, 0, 1),
        7 => new(0, -1, height, -1, 0, width, 0, 0, 1),
        8 => new(0, 1, 0, -1, 0, width, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
