using Android.Graphics;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.Phone.Writing;
using Java.Nio;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// Android's own decoder, which makes a picture smaller while it reads it: a photo of 50 megapixels is never whole in memory. It
/// turns a photo that is stored lying, too.
/// </summary>
internal static class PhotoScaler
{
    // Of a JPEG: the least at which nobody sees what is lost.
    private const int Quality = 90;

    /// <summary><see cref="MakeSmaller"/>.</summary>
    internal static DecodedPhoto Run(ReadOnlyMemory<byte> content, int orientation, int maxShortSide)
    {
        try
        {
            using var source = ImageDecoder.CreateSource(ByteBuffer.Wrap(content.ToArray())!);
            using var fits = new Fits(maxShortSide);
            using var bitmap = ImageDecoder.DecodeBitmap(source, fits);
            if (fits.Pixels > PrepareImage.MaxPixels)
            {
                return new PhotoHasTooManyPixels(fits.Width, fits.Height);
            }

            // What a phone adds for bright screens is not part of the picture.
            bitmap.Gainmap = null;
            using var turned = Turned(bitmap, orientation);
            return Save(turned, fits.MimeType) is { } made ? new MadePhoto(made, fits.Pixels) : new PhotoNotOpened();
        }
        catch (Exception e) when (e is Java.Lang.Throwable or IOException or OutOfMemoryException)
        {
            // Half a file, or one this phone has no decoder for.
            return new PhotoNotOpened();
        }
    }

    // The eight ways of EXIF: turned to the right, and seen in a mirror.
    private static Bitmap Turned(Bitmap bitmap, int orientation)
    {
        if (orientation is not (>= 2 and <= 8))
        {
            return bitmap;
        }

        using var turn = new Matrix();
        turn.SetRotate(orientation switch { 3 or 4 => 180, 5 or 6 => 90, 7 or 8 => 270, _ => 0 });
        if (orientation is 2 or 4 or 5 or 7)
        {
            turn.PostScale(-1, 1);
        }

        return Bitmap.CreateBitmap(bitmap, 0, 0, bitmap.Width, bitmap.Height, turn, filter: false)!;
    }

    // A photo as a JPEG. Anything else keeps every point as it is, unless that is too large to send and nobody can see through it.
    private static byte[]? Save(Bitmap bitmap, string? mimeType)
    {
        var isPhoto = mimeType is "image/jpeg" || (mimeType is "image/heic" or "image/heif" or "image/avif" && !bitmap.HasAlpha);
        var made = Compress(bitmap, isPhoto ? Bitmap.CompressFormat.Jpeg! : Bitmap.CompressFormat.Png!);
        return !isPhoto && made is { Length: > PrepareImage.MaxBytes } && IsOpaque(bitmap) ? Compress(bitmap, Bitmap.CompressFormat.Jpeg!) : made;
    }

    private static byte[]? Compress(Bitmap bitmap, Bitmap.CompressFormat format)
    {
        using var made = new MemoryStream();
        return bitmap.Compress(format, Quality, made) ? made.ToArray() : null;
    }

    // A screenshot says that it can be seen through, and has no place where it can.
    private static bool IsOpaque(Bitmap bitmap)
    {
        if (!bitmap.HasAlpha)
        {
            return true;
        }

        var line = new int[bitmap.Width];
        for (var y = 0; y < bitmap.Height; y++)
        {
            bitmap.GetPixels(line, 0, line.Length, 0, y, line.Length, 1);
            if (Array.Exists(line, p => (uint)p >> 24 != 0xFF))
            {
                return false;
            }
        }

        return true;
    }

    private sealed class Fits(int maxShortSide) : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        internal string? MimeType { get; private set; }

        internal int Width { get; private set; }

        internal int Height { get; private set; }

        internal long Pixels => (long)Width * Height;

        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            (MimeType, Width, Height) = (info.MimeType, info.Size.Width, info.Size.Height);

            // One with too many is not wanted: a single point of it is made.
            var part = Pixels > PrepareImage.MaxPixels ? 0 : Math.Min(1, (double)maxShortSide / Math.Min(Width, Height));
            decoder.Allocator = ImageDecoderAllocator.Software;
            decoder.SetTargetColorSpace(ColorSpace.Get(ColorSpace.Named.Srgb!));
            decoder.SetTargetSize(Math.Max(1, (int)(Width * part)), Math.Max(1, (int)(Height * part)));
        }
    }
}
