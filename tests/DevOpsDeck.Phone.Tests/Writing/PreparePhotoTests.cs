using System.Text;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.Phone.Writing;
using static DevOpsDeck.App.Tests.Support.SampleImages;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>What becomes of a file that was chosen for a comment, on real bytes of each kind.</summary>
public sealed class PreparePhotoTests
{
    private static readonly byte[] _private = Encoding.ASCII.GetBytes(Private);

    private static readonly MakeSmaller _never = static (_, _, _) => throw new InvalidOperationException("Not to be made smaller.");

    /// <summary>Where it was taken, the camera and the author are gone, also before the phone's own decoder sees it.</summary>
    [Test]
    public async Task Nothing_about_the_photo_is_left_in_it()
    {
        foreach (var (name, content) in new[]
        {
            ("a.png", Png(extra: [Chunk("tEXt", _private), Chunk("eXIf", Exif(1))])),
            ("a.jpg", Jpeg(Segment(0xE1, [.. "Exif\0\0"u8, .. Exif(1)]), Segment(0xFE, _private))),
            ("a.gif", Gif(GifExtension(0xFE, _private))),
            ("a.webp", WebP(WebPChunk("VP8X", 0x0C, 0, 0, 0, 3, 0, 0, 3, 0, 0), WebPChunk("VP8L", 0x2F, 3, 0xC0, 0, 0), WebPChunk("EXIF", Exif(1)), WebPChunk("XMP ", _private))),
        })
        {
            await Assert.That(content.AsSpan().IndexOf(_private)).IsGreaterThan(0).Because(name);
            var ready = Ready(PreparePhoto.Run(name, content, [], _never));
            await Assert.That(ready.Image.Name).IsEqualTo(name);
            await Assert.That(ready.IsSmaller).IsFalse();
            await Assert.That(ready.Image.Content.Span.IndexOf(_private)).IsEqualTo(-1).Because(name);
        }

        // One that lies is turned by the phone, which is given only the number that says so.
        byte[]? given = null;
        var lying = Jpeg(Segment(0xE1, [.. "Exif\0\0"u8, .. Exif(6)]));
        _ = PreparePhoto.Run("a.jpg", lying, [], (clean, _, _) =>
        {
            given = clean.ToArray();
            return new MadePhoto(Png(), 16);
        });
        await Assert.That(given!.AsSpan().IndexOf(_private)).IsEqualTo(-1);
    }

    /// <summary>Android's decoder does not turn a PNG by what it says of itself, so it is told apart from it.</summary>
    [Test]
    public async Task A_lying_png_is_turned_by_the_app_and_a_jpeg_by_the_decoder()
    {
        List<(byte[] Content, int Orientation)> given = [];
        DecodedPhoto Note(ReadOnlyMemory<byte> content, int orientation, int most)
        {
            given.Add((content.ToArray(), orientation));
            return new PhotoNotOpened();
        }

        _ = PreparePhoto.Run("a.png", Png(4, 3, Chunk("eXIf", Exif(6))), [], Note);
        _ = PreparePhoto.Run("a.jpg", Jpeg(Segment(0xE1, [.. "Exif\0\0"u8, .. Exif(6)])), [], Note);
        await Assert.That(given[0].Orientation).IsEqualTo(6);
        await Assert.That(given[0].Content).IsEquivalentTo(Png(4, 3));
        await Assert.That(given[1].Orientation).IsEqualTo(1);
        await Assert.That(ImageHeader.Read(given[1].Content, ImageFormat.Jpeg)!.Value.Orientation).IsEqualTo(6);
    }

    /// <summary>Only the shorter side counts: a photo of 4:3 becomes 2,560 x 1,920, and a long screenshot keeps its words.</summary>
    [Test]
    public async Task A_large_one_is_made_smaller_and_what_the_phone_made_is_checked_again()
    {
        var large = Png(PreparePhoto.MaxShortSide + 1, 2560);
        var asked = 0;
        var ready = Ready(PreparePhoto.Run("Photo 1.png", large, ["Photo-1.png"], (_, _, most) =>
        {
            asked = most;
            return new MadePhoto(Png(most, 2559, Chunk("tEXt", _private)), 1921L * 2560);
        }));
        await Assert.That(asked).IsEqualTo(1920);
        await Assert.That(ready.IsSmaller).IsTrue();
        await Assert.That(ready.Image.Name).IsEqualTo("Photo-1-2.png");
        await Assert.That(ready.Image.Content.ToArray()).IsEquivalentTo(Png(PreparePhoto.MaxShortSide, 2559));

        // As large as it may be stays as it is.
        foreach (var (width, height) in new[] { (1080, 12000), (12000, 1080), (2560, 1920) })
        {
            await Assert.That(Ready(PreparePhoto.Run("a.png", Png(width, height), [], _never)).IsSmaller).IsFalse();
        }

        // The phone could not, or did not.
        foreach (var made in new DecodedPhoto[] { new PhotoNotOpened(), new MadePhoto(large, 1), new MadePhoto([1, 2, 3], 1) })
        {
            await Assert.That(Reason(PreparePhoto.Run("a.png", large, [], (_, _, _) => made))).IsEqualTo("a.png could not be read: the phone cannot open it.");
        }
    }

    /// <summary>The limit is for what is sent. "Made smaller" is said of its pixels, not of its bytes.</summary>
    [Test]
    public async Task A_large_file_is_saved_anew_and_refused_only_when_that_is_too_large()
    {
        var heavy = Png(4, 3, Chunk("IDAT", new byte[PrepareImage.MaxBytes]));
        var ready = Ready(PreparePhoto.Run("a.png", heavy, [], static (_, _, _) => new MadePhoto(Jpeg(), 1)));
        await Assert.That(ready.Image.Name).IsEqualTo("a.jpg");
        await Assert.That(ready.IsSmaller).IsFalse();
        await Assert.That(Reason(PreparePhoto.Run("a.png", heavy, [], (_, _, _) => new MadePhoto(heavy, 12))))
            .IsEqualTo("a.png is over 20 MB also after the app saved it anew, and that is the most an image can be.");
        await Assert.That(Reason(PreparePhoto.Run("a.png", new byte[PreparePhoto.MaxFileBytes + 1], [], _never))).IsEqualTo("a.png is larger than 60 MB, the most the app can read.");
    }

    /// <summary>Many phones save photos so. The phone makes a new image of it, and the file itself never goes on.</summary>
    [Test]
    public async Task A_photo_a_text_cannot_hold_is_made_into_one_it_can()
    {
        foreach (var brand in new[] { "heic", "mif1", "avif" })
        {
            byte[] file = [0, 0, 0, 24, .. "ftyp"u8, .. Encoding.ASCII.GetBytes(brand), .. _private];
            var ready = Ready(PreparePhoto.Run("Harbour.heic", file, [], static (_, _, _) => new MadePhoto(Jpeg(), 16)));
            await Assert.That(ready.Image.Name).IsEqualTo("Harbour.jpg");
            await Assert.That(ready.Image.Format).IsEqualTo(ImageFormat.Jpeg);
            await Assert.That(ready.Image.Content.Span.IndexOf(_private)).IsEqualTo(-1);

            // Also when the phone gives it back as it was.
            await Assert.That(Reason(PreparePhoto.Run("Harbour.heic", file, [], (same, _, _) => new MadePhoto(same.ToArray(), 16)))).Contains("the phone cannot open it");
            await Assert.That(Reason(PreparePhoto.Run("Harbour.heic", file, [], static (_, _, _) => new PhotoHasTooManyPixels(10000, 8000)))).Contains("10000 × 8000 pixels");
        }

        await Assert.That(Reason(PreparePhoto.Run("a.heic", (byte[])[0, 0, 0, 24, .. "ftyphevc"u8, 0, 0], [], _never))).Contains(" moves.");
        await Assert.That(Reason(PreparePhoto.Run("a.mp4", (byte[])[0, 0, 0, 24, .. "ftypisom"u8, 0, 0], [], _never))).Contains("is not an image");
    }

    /// <summary>Android's picker says a photo's number for its name: neither the text nor a refusal has it.</summary>
    [Test]
    public async Task A_number_is_no_name()
    {
        await Assert.That(Ready(PreparePhoto.Run("1000000018.png", Png(), ["image-1.png"], _never)).Image.Name).IsEqualTo("image-2.png");
        await Assert.That(Reason(PreparePhoto.Run("18.png", (byte[])[1, 2, 3], [], _never))).StartsWith("The image is not an image");
    }

    [Test]
    public async Task One_that_moves_or_cannot_be_read_is_refused_in_words()
    {
        byte[] picture = [0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0];
        var frame = WebPChunk("ANMF", [.. new byte[16], .. WebPChunk("VP8L", 0x2F, 3, 0xC0, 0, 0)]);
        foreach (var (name, content) in new[]
        {
            ("a.gif", Gif(picture)),
            ("a.png", Png(extra: Chunk("acTL", [0, 0, 0, 2, 0, 0, 0, 0]))),
            ("a.webp", WebP(WebPChunk("VP8X", 0x02, 0, 0, 0, 3, 0, 0, 3, 0, 0), WebPChunk("ANIM", 0, 0, 0, 0, 0, 0), frame, frame)),
        })
        {
            await Assert.That(Reason(PreparePhoto.Run(name, content, [], _never))).IsEqualTo($"{name} moves. The app adds only images that stand still, so it was not added.");
        }

        await Assert.That(Reason(PreparePhoto.Run("a.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), [], _never))).Contains("a.svg is not an image");
        await Assert.That(Reason(PreparePhoto.Run("a.png", Png().AsMemory()[..^9], [], _never))).IsEqualTo("a.png could not be read: the image is damaged or not complete.");
        await Assert.That(Reason(PreparePhoto.Run(null, null, [], _never))).IsEqualTo("The image could not be read.");
    }

    private static PhotoReady Ready(PreparedPhoto prepared) => prepared is PhotoReady ready ? ready : throw new InvalidOperationException(Reason(prepared));

    private static string Reason(PreparedPhoto prepared) => prepared is ImageRefusal refusal ? refusal.Reason : throw new InvalidOperationException("It was taken.");
}
