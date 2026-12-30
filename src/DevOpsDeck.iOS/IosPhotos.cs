using CoreGraphics;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.Phone.Writing;
using Foundation;
using ImageIO;
using UIKit;
using Property = ImageIO.CGImageProperties;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// iOS's own decoder, which makes a picture smaller while it reads it, so a large photo is never whole in memory. It turns
/// a photo that is stored lying, too.
/// </summary>
internal static class IosPhotos
{
    // Of a JPEG: the least at which nobody sees what is lost.
    private const float Quality = 0.9f;

    /// <summary><see cref="MakeSmaller"/>.</summary>
    internal static DecodedPhoto Run(ReadOnlyMemory<byte> content, int orientation, int maxShortSide)
    {
        try
        {
            using var data = NSData.FromArray(content.ToArray());
            using var source = CGImageSource.FromData(data);
            using var about = source?.CopyProperties((NSDictionary?)null, 0);
            if (source is null || about?[Property.PixelWidth] is not NSNumber { Int32Value: var width }
                || about[Property.PixelHeight] is not NSNumber { Int32Value: var height })
            {
                return new PhotoNotOpened();
            }

            if ((long)width * height > PrepareImage.MaxPixels)
            {
                return new PhotoHasTooManyPixels(width, height);
            }

            var part = Math.Min(1, (double)maxShortSide / Math.Min(width, height));
            var options = new CGImageThumbnailOptions
            {
                CreateThumbnailFromImageAlways = true,
                CreateThumbnailWithTransform = true,
                MaxPixelSize = (int)Math.Round(Math.Max(width, height) * part),
            };
            using var small = source.CreateThumbnail(0, options);
            if (small is null)
            {
                return new PhotoNotOpened();
            }

            // A PNG came without what says how to turn it, which is said here; a JPEG is turned by the decoder.
            using var image = UIImage.FromImage(small, 1, Turn(orientation));
            var opaque = small.AlphaInfo is CGImageAlphaInfo.None or CGImageAlphaInfo.NoneSkipFirst or CGImageAlphaInfo.NoneSkipLast;
            using var format = new UIGraphicsImageRendererFormat { Scale = 1, Opaque = opaque };
            using var renderer = new UIGraphicsImageRenderer(image.Size, format);
            using var upright = renderer.CreateImage(_ => image.Draw(new CGRect(CGPoint.Empty, image.Size)));

            var isPhoto = source.TypeIdentifier is "public.jpeg" or "public.heic" or "public.heif";
            var made = Saved(upright, isPhoto);
            if (!isPhoto && opaque && made is { Length: > PrepareImage.MaxBytes })
            {
                made = Saved(upright, photo: true);
            }

            return made is null ? new PhotoNotOpened() : new MadePhoto(made, (long)width * height);
        }
#pragma warning disable CA1031 // Half a file, or one the phone has no decoder for.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new PhotoNotOpened();
        }
    }

    private static byte[]? Saved(UIImage image, bool photo)
    {
        using var saved = photo ? image.AsJPEG(Quality) : image.AsPNG();
        return saved?.ToArray();
    }

    // The eight ways of EXIF: turned, and seen in a mirror.
    private static UIImageOrientation Turn(int orientation) => orientation switch
    {
        2 => UIImageOrientation.UpMirrored,
        3 => UIImageOrientation.Down,
        4 => UIImageOrientation.DownMirrored,
        5 => UIImageOrientation.LeftMirrored,
        6 => UIImageOrientation.Right,
        7 => UIImageOrientation.RightMirrored,
        8 => UIImageOrientation.Left,
        _ => UIImageOrientation.Up,
    };
}
