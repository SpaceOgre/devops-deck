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
    [Arguments("Skärmbild 2026-12-24 (3).PNG", "Skärmbild-2026-12-24-3.png")]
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
    [Arguments(1L, "1 KB")]
    [Arguments(421_888L, "412 KB")]
    [Arguments(1_572_864L, "1.5 MB")]
    public async Task A_size_is_short(long bytes, string expected) => await Assert.That(TextImage.SizeText(bytes)).IsEqualTo(expected);
}
