using Avalonia;
using Avalonia.Media.Imaging;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using SkiaSharp;

namespace DevOpsDeck.App.UiTests.Shared.Images;

/// <summary>A photo stored lying stands upright in the list's small picture and in the preview, decoded by the app's own decoder.</summary>
public class UprightPictureTests
{
    // Each corner of the upright picture in a colour of its own.
    private static readonly SKColor[] _corners = [SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.White];

    [Test]
    public async Task A_photo_is_upright_for_every_way_it_can_be_stored()
    {
        var wrong = await HeadlessApp.RunAsync(async () =>
        {
            List<string> found = [];
            for (var orientation = 1; orientation <= 8; orientation++)
            {
                if (PrepareImage.Run("photo.jpg", Photo(orientation), []) is not TextImage image)
                {
                    found.Add($"{orientation}: not taken");
                    continue;
                }

                var images = new TextImages(Target(), ImageWords.Comment, () => string.Empty, _ => { });
                images.Take([new TextImageRow(image, image.Name, "later")]);
                await using var shown = await images.Preview.OpenAsync(new Uri(images.Preview.Resolve(image.Name, isImage: true)!), CancellationToken.None);
                using var upright = new Bitmap(shown);
                Check($"{orientation} in the preview", upright, found);
                using var content = UprightPicture.Of(image);
                using var small = Bitmap.DecodeToWidth(content, 32);
                Check($"{orientation} small", small, found);
            }

            return found;
        });

        await Assert.That(wrong).IsEmpty();
    }

    private static ImageTarget Target()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        return ImageTarget.ForWorkItem(fixtures.Connection, 4101, "User Story 4101");
    }

    private static void Check(string what, Bitmap picture, List<string> found)
    {
        var png = new MemoryStream();
        picture.Save(png, PngBitmapEncoderOptions.Default);
        using var pixels = SKBitmap.Decode(png.ToArray());
        if (pixels.Width * 2 != pixels.Height)
        {
            found.Add($"{what}: {pixels.Width} × {pixels.Height}");
            return;
        }

        var (right, bottom) = (pixels.Width * 3 / 4, pixels.Height * 3 / 4);
        SKColor[] seen = [pixels.GetPixel(right / 3, bottom / 3), pixels.GetPixel(right, bottom / 3), pixels.GetPixel(right / 3, bottom), pixels.GetPixel(right, bottom)];
        for (var i = 0; i < 4; i++)
        {
            if (Math.Abs(seen[i].Red - _corners[i].Red) + Math.Abs(seen[i].Green - _corners[i].Green) + Math.Abs(seen[i].Blue - _corners[i].Blue) > 60)
            {
                found.Add($"{what}: corner {i} is {seen[i]}");
            }
        }
    }

    // A real JPEG of 64 × 128 as a camera held that way stores it, with the number that says so.
    private static byte[] Photo(int orientation)
    {
        var isAcross = orientation >= 5;
        var (width, height) = isAcross ? (128, 64) : (64, 128);
        using var stored = new SKBitmap(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                // Where this stored point is seen, by EXIF's words for where row 0 and column 0 are.
                var (seenX, seenY) = orientation switch
                {
                    2 => (width - 1 - x, y),
                    3 => (width - 1 - x, height - 1 - y),
                    4 => (x, height - 1 - y),
                    5 => (y, x),
                    6 => (height - 1 - y, x),
                    7 => (height - 1 - y, width - 1 - x),
                    8 => (y, width - 1 - x),
                    _ => (x, y),
                };
                stored.SetPixel(x, y, _corners[(seenX >= 32 ? 1 : 0) + (seenY >= 64 ? 2 : 0)]);
            }
        }

        using var data = stored.Encode(SKEncodedImageFormat.Jpeg, 95);
        var jpeg = data.ToArray();
        return [.. jpeg[..2], .. SampleImages.Segment(0xE1, [.. "Exif\0\0"u8, .. SampleImages.Exif(orientation)]), .. jpeg[2..]];
    }
}
