using Android.Graphics;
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

    /// <summary><see cref="Phone.Writing.MakeSmaller"/>.</summary>
    internal static byte[]? Run(ReadOnlyMemory<byte> clean, int maxSide)
    {
        try
        {
            using var source = ImageDecoder.CreateSource(ByteBuffer.Wrap(clean.ToArray())!);
            using var fits = new Fits(maxSide);
            using var bitmap = ImageDecoder.DecodeBitmap(source, fits);

            // What a phone adds for bright screens is not part of the picture.
            bitmap.Gainmap = null;
            using var made = new MemoryStream();
            var format = fits.IsJpeg ? Bitmap.CompressFormat.Jpeg! : Bitmap.CompressFormat.Png!;
            return bitmap.Compress(format, Quality, made) ? made.ToArray() : null;
        }
        catch (Exception e) when (e is Java.Lang.Throwable or IOException or OutOfMemoryException)
        {
            // Half a file, or one this phone has no decoder for.
            return null;
        }
    }

    private sealed class Fits(int maxSide) : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        internal bool IsJpeg { get; private set; }

        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            IsJpeg = info.MimeType == "image/jpeg";
            var (width, height) = (info.Size.Width, info.Size.Height);
            var part = Math.Min(1, (double)maxSide / Math.Max(width, height));
            decoder.Allocator = ImageDecoderAllocator.Software;
            decoder.SetTargetColorSpace(ColorSpace.Get(ColorSpace.Named.Srgb!));
            decoder.SetTargetSize(Math.Max(1, (int)(width * part)), Math.Max(1, (int)(height * part)));
        }
    }
}
