using System.Text;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.Phone.Writing;
using static DevOpsDeck.App.Tests.Support.SampleImages;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>What becomes of a file that was chosen for a comment, on real bytes of each kind.</summary>
public sealed class PreparePhotoTests
{
    private static readonly byte[] _private = Encoding.ASCII.GetBytes(Private);

    private static readonly MakeSmaller _never = static (_, _) => throw new InvalidOperationException("Not to be made smaller.");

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
        _ = PreparePhoto.Run("a.jpg", lying, [], (clean, _) =>
        {
            given = clean.ToArray();
            return Png();
        });
        await Assert.That(given!.AsSpan().IndexOf(_private)).IsEqualTo(-1);
    }

    [Test]
    public async Task A_large_one_is_made_smaller_and_what_the_phone_made_is_checked_again()
    {
        var large = Png(PreparePhoto.MaxSide + 1, 2);
        var asked = 0;
        var ready = Ready(PreparePhoto.Run("Photo 1.png", large, ["Photo-1.png"], (_, most) =>
        {
            asked = most;
            return Png(most, 2, Chunk("tEXt", _private));
        }));
        await Assert.That(asked).IsEqualTo(PreparePhoto.MaxSide);
        await Assert.That(ready.IsSmaller).IsTrue();
        await Assert.That(ready.Image.Name).IsNotEqualTo("Photo-1.png");
        await Assert.That(ready.Image.Content.ToArray()).IsEquivalentTo(Png(PreparePhoto.MaxSide, 2));

        // As large as it may be stays as it is.
        await Assert.That(Ready(PreparePhoto.Run("a.png", Png(PreparePhoto.MaxSide, 2), [], _never)).IsSmaller).IsFalse();

        // The phone could not, or did not.
        await Assert.That(Reason(PreparePhoto.Run("a.png", large, [], static (_, _) => null))).IsEqualTo("a.png could not be read: the phone cannot open it.");
        await Assert.That(Reason(PreparePhoto.Run("a.png", large, [], (_, _) => large))).IsEqualTo("a.png could not be read: the phone cannot open it.");
        await Assert.That(Reason(PreparePhoto.Run("a.png", large, [], static (_, _) => [1, 2, 3]))).IsEqualTo("a.png could not be read: the phone cannot open it.");
    }

    /// <summary>Android's picker says a photo's number for its name: neither the text nor a refusal has it.</summary>
    [Test]
    public async Task A_number_is_no_name()
    {
        await Assert.That(Ready(PreparePhoto.Run("1000000018.png", Png(), ["image-1.png"], _never)).Image.Name).IsEqualTo("image-2.png");
        await Assert.That(Reason(PreparePhoto.Run("18.png", [1, 2, 3], [], _never))).StartsWith("The image is not an image");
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
        await Assert.That(Reason(PreparePhoto.Run("a.png", Png()[..^9], [], _never))).IsEqualTo("a.png could not be read: the image is damaged or not complete.");
        await Assert.That(Reason(PreparePhoto.Run(null, null, [], _never))).IsEqualTo("The image could not be read.");
        await Assert.That(Reason(PreparePhoto.Run("a.png", new byte[PrepareImage.MaxBytes + 1], [], _never))).Contains("20 MB");
    }

    private static PhotoReady Ready(PreparedPhoto prepared) => prepared is PhotoReady ready ? ready : throw new InvalidOperationException(Reason(prepared));

    private static string Reason(PreparedPhoto prepared) => prepared is ImageRefusal refusal ? refusal.Reason : throw new InvalidOperationException("It was taken.");
}
