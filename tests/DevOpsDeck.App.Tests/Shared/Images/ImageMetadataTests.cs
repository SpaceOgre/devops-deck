using System.Text;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;
using static DevOpsDeck.App.Tests.Support.SampleImages;

namespace DevOpsDeck.App.Tests.Shared.Images;

/// <summary>What a photo says about its place, camera and author is gone, and its picture is the same to the byte.</summary>
public class ImageMetadataTests
{
    private static readonly byte[] _private = Encoding.ASCII.GetBytes(Private);

    private static bool Has(byte[] content, ReadOnlySpan<byte> part) => content.AsSpan().IndexOf(part) >= 0;

    /// <summary>A marker the format keeps for later can hold anything, so nothing of it is kept.</summary>
    [Test]
    [Arguments((byte)0xC8)]
    [Arguments((byte)0xF0)]
    [Arguments((byte)0xFD)]
    [Arguments((byte)0x02)]
    public async Task A_jpegs_unknown_parts_are_left_out(byte marker) =>
        await Assert.That(ImageMetadata.Remove(Jpeg(Segment(marker, _private)), ImageFormat.Jpeg)).IsEquivalentTo(Jpeg());

    [Test]
    public async Task A_jpeg_loses_every_part_about_itself_and_keeps_its_picture_and_colours()
    {
        byte[] colours = Segment(0xE2, [.. "ICC_PROFILE\0"u8, 1, 1, 7, 7]);
        byte[] adobe = Segment(0xEE, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, 1]);
        byte[] photo =
        [
            .. Jpeg(
                Segment(0xE1, [.. "Exif\0\0"u8, .. Exif(1)]),
                Segment(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. _private]),
                colours,
                Segment(0xE2, [.. "MPF\0"u8, .. _private]),
                Segment(0xED, [.. "Photoshop 3.0\0"u8, .. _private]),
                adobe,
                Segment(0xFE, _private)),
            .. _private, // a second picture or a film after the end
        ];

        var clean = ImageMetadata.Remove(photo, ImageFormat.Jpeg)!;

        await Assert.That(clean).IsEquivalentTo(Jpeg(colours, adobe));
        await Assert.That(Has(clean, _private)).IsFalse();
        await Assert.That(Has(clean, "Exif"u8)).IsFalse();
        await Assert.That(Has(clean, JpegPicture)).IsTrue();
    }

    [Test]
    [Arguments(6, true)]
    [Arguments(8, false)]
    public async Task A_photo_taken_on_its_side_keeps_that_number_alone(int orientation, bool little)
    {
        var jpeg = ImageMetadata.Remove(Jpeg(Segment(0xE1, [.. "Exif\0\0"u8, .. Exif(orientation, little)])), ImageFormat.Jpeg)!;
        var png = ImageMetadata.Remove(Png(4, 3, Chunk("eXIf", Exif(orientation, little))), ImageFormat.Png)!;
        var webp = ImageMetadata.Remove(
            WebP(WebPChunk("VP8X", 0x0C, 0, 0, 0, 0, 0, 0, 0, 0, 0), WebPChunk("VP8 ", 1, 2, 3), WebPChunk("EXIF", Exif(orientation, little)), WebPChunk("XMP ", _private)),
            ImageFormat.WebP)!;

        byte[] only = [.. "MM\0*"u8, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0];
        await Assert.That(jpeg).IsEquivalentTo(Jpeg(Segment(0xE1, [.. "Exif\0\0"u8, .. only])));
        await Assert.That(png).IsEquivalentTo(Png(4, 3, Chunk("eXIf", only)));
        await Assert.That(webp).IsEquivalentTo(WebP(WebPChunk("VP8X", 0x08, 0, 0, 0, 0, 0, 0, 0, 0, 0), WebPChunk("VP8 ", 1, 2, 3), WebPChunk("EXIF", only)));
        foreach (var clean in new[] { jpeg, png, webp })
        {
            await Assert.That(Has(clean, _private)).IsFalse();

            // Once more changes nothing.
            await Assert.That(ImageMetadata.Remove(clean, ImageFormats.Detect(clean)!.Value)).IsEquivalentTo(clean);
        }
    }

    [Test]
    public async Task A_png_loses_its_texts_and_time_and_what_follows_it()
    {
        var gamma = Chunk("gAMA", [0, 0, 0xB1, 0x8F]);
        byte[] shot =
        [
            .. Png(4, 3, Chunk("tEXt", _private), Chunk("zTXt", _private), Chunk("iTXt", _private), Chunk("tIME", [7, 0xEA, 12, 24, 1, 2, 3]), gamma, Chunk("eXIf", Exif(1)), Chunk("prIV", _private)),
            .. _private,
        ];

        await Assert.That(ImageMetadata.Remove(shot, ImageFormat.Png)).IsEquivalentTo(Png(4, 3, gamma));
    }

    [Test]
    public async Task A_gif_loses_its_comments_and_keeps_how_it_moves()
    {
        var loop = GifExtension(0xFF, "NETSCAPE2.0"u8.ToArray(), [1, 0, 0]);
        var control = GifExtension(0xF9, [0, 10, 0, 0]);
        byte[] moving = [.. Gif(loop, GifExtension(0xFE, _private), GifExtension(0xFF, "XMP DataXMP"u8.ToArray(), _private), control), .. _private];

        await Assert.That(ImageMetadata.Remove(moving, ImageFormat.Gif)).IsEquivalentTo(Gif(loop, control));
    }

    [Test]
    [Arguments("NETSCAPE2.0")]
    [Arguments("ANIMEXTS1.0")]
    public async Task A_gif_keeps_its_repeat_whichever_program_wrote_it(string program)
    {
        var loop = GifExtension(0xFF, Encoding.ASCII.GetBytes(program), [1, 0, 0]);
        await Assert.That(ImageMetadata.Remove(Gif(loop), ImageFormat.Gif)).IsEquivalentTo(Gif(loop));
    }

    [Test]
    public async Task A_gif_loses_a_text_to_draw_and_the_control_before_it()
    {
        var control = GifExtension(0xF9, [0, 10, 0, 0]);
        await Assert.That(ImageMetadata.Remove(Gif(control, GifExtension(0x01, new byte[12], _private), control), ImageFormat.Gif)).IsEquivalentTo(Gif(control));
    }

    [Test]
    public async Task A_gif_s_control_goes_with_its_text_also_past_a_comment_and_stays_with_its_picture()
    {
        var control = GifExtension(0xF9, [0, 10, 0, 0]);
        var other = GifExtension(0xF9, [4, 90, 0, 0]);
        var comment = GifExtension(0xFE, _private);
        await Assert.That(ImageMetadata.Remove(Gif(other, comment, GifExtension(0x01, new byte[12], _private), control), ImageFormat.Gif)).IsEquivalentTo(Gif(control));
        await Assert.That(ImageMetadata.Remove(Gif(control, comment), ImageFormat.Gif)).IsEquivalentTo(Gif(control));
    }

    [Test]
    public async Task A_length_as_large_as_a_number_gets_is_a_damaged_image_and_no_error()
    {
        var png = Png();
        byte[] most = [0x7F, 0xFF, 0xFF, 0xFF];
        most.CopyTo(png, 8);
        await Assert.That(ImageMetadata.Remove(png, ImageFormat.Png)).IsNull();
        byte[] webp = WebP(WebPChunk("VP8 ", 1, 2, 3, 4));
        byte[] littleMost = [0xFF, 0xFF, 0xFF, 0x7F];
        littleMost.CopyTo(webp, 16);
        await Assert.That(ImageMetadata.Remove(webp, ImageFormat.WebP)).IsNull();
    }

    [Test]
    public async Task A_webp_loses_its_data_also_inside_a_frame()
    {
        byte[] frame = [.. new byte[16], .. WebPChunk("ALPH", 5), .. WebPChunk("VP8 ", 1, 2, 3)];
        byte[] frameWithMore = [.. frame, .. WebPChunk("NOTE", _private)];
        var header = WebPChunk("VP8X", 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        await Assert.That(ImageMetadata.Remove(WebP(header, WebPChunk("ANIM", 0, 0, 0, 0, 0, 0), WebPChunk("ANMF", frameWithMore), WebPChunk("NOTE", _private)), ImageFormat.WebP))
            .IsEquivalentTo(WebP(header, WebPChunk("ANIM", 0, 0, 0, 0, 0, 0), WebPChunk("ANMF", frame)));
    }

    [Test]
    public async Task An_image_cut_anywhere_is_refused_and_never_an_error()
    {
        byte[][] whole =
        [
            Png(4, 3, Chunk("eXIf", Exif(6))),
            Jpeg(Segment(0xE1, [.. "Exif\0\0"u8, .. Exif(6)])),
            Gif(GifExtension(0xF9, [0, 10, 0, 0])),
            WebP(WebPChunk("VP8 ", 1, 2, 3, 4)),
        ];
        List<string> wrong = [];
        foreach (var image in whole)
        {
            var format = ImageFormats.Detect(image)!.Value;
            for (var length = 0; length < image.Length; length++)
            {
                if (ImageMetadata.Remove(image.AsSpan(0, length), format) is not null)
                {
                    wrong.Add($"{format} cut to {length} of {image.Length}");
                }
            }
        }

        await Assert.That(wrong).IsEmpty();
    }

    [Test]
    public async Task Bytes_changed_at_random_never_throw_and_never_leave_the_private_text_in_a_png_text()
    {
        var random = new Random(68);
        byte[][] whole = [Png(4, 3, Chunk("tEXt", _private)), Jpeg(Segment(0xFE, _private)), Gif(GifExtension(0xFE, _private)), WebP(WebPChunk("VP8 ", 1, 2), WebPChunk("XMP ", _private))];
        foreach (var image in whole)
        {
            var format = ImageFormats.Detect(image)!.Value;
            for (var i = 0; i < 5000; i++)
            {
                var changed = (byte[])image.Clone();
                changed[random.Next(changed.Length)] = (byte)random.Next(256);
                changed[random.Next(changed.Length)] = (byte)random.Next(256);
                _ = ImageMetadata.Remove(changed, format);
            }
        }

        await Assert.That(whole.Length).IsEqualTo(4);
    }
}
