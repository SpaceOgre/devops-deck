using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Images;

/// <summary>Which files become an image of a text, and what they are called there.</summary>
public class PrepareImageTests
{
    private static string Reason(PreparedImage prepared) => prepared is ImageRefusal refusal ? refusal.Reason : "taken";

    [Test]
    public async Task What_a_file_is_comes_from_its_content_and_its_extension_follows()
    {
        var image = PrepareImage.Run("holiday.png", SampleImages.Jpeg(), []) is TextImage taken ? taken : null;

        await Assert.That(image!.Name).IsEqualTo("holiday.jpg");
        await Assert.That(image.Format).IsEqualTo(ImageFormat.Jpeg);
        await Assert.That(image.Markdown).IsEqualTo("![holiday](holiday.jpg)");
    }

    [Test]
    public async Task What_is_not_an_image_or_is_broken_is_refused_with_the_reason()
    {
        await Assert.That(Reason(PrepareImage.Run(@"C:\shots\logo.svg", "<svg xmlns='http://www.w3.org/2000/svg'/>"u8, [])))
            .IsEqualTo("logo.svg is not an image the text can hold: PNG, JPEG, GIF or WebP.");
        await Assert.That(Reason(PrepareImage.Run("run.png", "MZ"u8, []))).Contains("is not an image");
        await Assert.That(Reason(PrepareImage.Run("half.png", SampleImages.Png().AsSpan(0, 40), []))).Contains("damaged or not complete");
        await Assert.That(Reason(PrepareImage.Run(null, new byte[PrepareImage.MaxBytes + 1], []))).IsEqualTo("What was pasted is larger than 20 MB, the most an image can be.");
    }

    [Test]
    [Arguments(null, "image-1.png")]
    [Arguments("", "image-1.png")]
    [Arguments("ledger-import.png", "ledger-import.png")]
    [Arguments("Skärmbild 2026-12-24 (3).PNG", "Skarmbild-2026-12-24-3.png")]
    [Arguments("Blåbær på ø, straße.png", "Blabaer-pa-o-strasse.png")]
    [Arguments("снимок.png", "image-1.png")]
    [Arguments("a](https://example.com) ![b.png", "example-com-b.png")]
    [Arguments("../../etc/passwd", "passwd.png")]
    [Arguments(@"..\..\x%2F..%5Cy?.png", "x-2F-5Cy.png")]
    [Arguments("<script>.png", "script.png")]
    [Arguments("***.png", "image-1.png")]
    public async Task A_name_holds_nothing_that_means_something_in_a_text_or_an_address(string? fileName, string expected) =>
        await Assert.That(PrepareImage.NameFor(fileName, ImageFormat.Png, [])).IsEqualTo(expected);

    [Test]
    public async Task Two_of_a_name_are_told_apart()
    {
        await Assert.That(PrepareImage.NameFor("Chart.png", ImageFormat.Png, ["chart.png", "chart-2.png"])).IsEqualTo("Chart-3.png");
        await Assert.That(PrepareImage.NameFor(null, ImageFormat.Png, ["image-1.png"])).IsEqualTo("image-2.png");
        await Assert.That(PrepareImage.NameFor(new string('a', 300) + ".png", ImageFormat.Png, []).Length).IsLessThanOrEqualTo(70);
    }

    [Test]
    public async Task An_image_of_enormous_dimensions_is_refused_before_it_is_decoded()
    {
        byte[][] enormous =
        [
            Sized(60_000, 60_000),
            SampleImages.Jpeg(SampleImages.Segment(0xC0, 8, 0xEA, 0x60, 0xEA, 0x60, 3)),
            [.. "GIF89a"u8, 0x60, 0xEA, 0x60, 0xEA, .. SampleImages.Gif()[10..]],
            WithFrame(0, 0, 0xFFFF, 0xFFFF),
            WithFrame(0xFFFF, 0xFFFF, 1, 1),
            SampleImages.WebP(SampleImages.WebPChunk("VP8X", 0, 0, 0, 0, 0x5F, 0xEA, 0, 0x5F, 0xEA, 0), SampleImages.WebPChunk("VP8L", 0x2F, 0, 0, 0, 0)),
            SampleImages.WebP(SampleImages.WebPChunk("VP8L", 0x2F, 0xFF, 0xFF, 0xFF, 0x0F)),
        ];
        foreach (var image in enormous)
        {
            await Assert.That(Reason(PrepareImage.Run("big", image, []))).Contains("more than 70 million, the most an image can have.");
        }

        // The largest counts, and a frame inside the screen changes nothing.
        await Assert.That(ImageHeader.Read(WithFrame(0, 0, 4000, 3000), ImageFormat.Gif)).IsEqualTo(new ImageHeader(4000, 3000, 1));
        await Assert.That(ImageHeader.Read(SampleImages.Gif(), ImageFormat.Gif)).IsEqualTo(new ImageHeader(1, 1, 1));

        await Assert.That(Reason(PrepareImage.Run("phone.png", Sized(9248, 6936), []))).IsEqualTo("taken");
        await Assert.That(Reason(PrepareImage.Run("none.png", Sized(0, 5), []))).Contains("damaged");
    }

    // A screen of 1 x 1 whose second frame stands and is as large as told.
    private static byte[] WithFrame(int left, int top, int width, int height)
    {
        byte[] frame = [0x2C, .. new[] { left, top, width, height }.SelectMany(n => (byte[])[(byte)n, (byte)(n >> 8)]), 0, 2, 2, 0x44, 1, 0];
        return [.. SampleImages.Gif()[..^1], .. frame, 0x3B];
    }

    // A small PNG that only says it is this large.
    private static byte[] Sized(int width, int height)
    {
        byte[] header = [0, 0, (byte)(width >> 8), (byte)width, 0, 0, (byte)(height >> 8), (byte)height, 8, 2, 0, 0, 0];
        return [.. SampleImages.Png()[..8], .. SampleImages.Chunk("IHDR", header), .. SampleImages.Png()[33..]];
    }

    [Test]
    [Arguments(1L, "1 KB")]
    [Arguments(421_888L, "412 KB")]
    [Arguments(1_572_864L, "1.5 MB")]
    public async Task A_size_is_short(long bytes, string expected) => await Assert.That(TextImage.SizeText(bytes)).IsEqualTo(expected);
}
