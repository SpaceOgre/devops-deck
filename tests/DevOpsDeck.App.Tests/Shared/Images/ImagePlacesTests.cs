using DevOpsDeck.App.Shared.Images;

namespace DevOpsDeck.App.Tests.Shared.Images;

/// <summary>Where a text shows an image: only where the preview's own parser sees one.</summary>
public class ImagePlacesTests
{
    private static readonly Dictionary<string, string> _address = new() { ["a.png"] = "https://dev.azure.com/o/_apis/x" };

    [Test]
    [Arguments("![a](a.png)", "![a](https://dev.azure.com/o/_apis/x)")]
    [Arguments("Before ![a](a.png \"title\") after", "Before ![a](https://dev.azure.com/o/_apis/x \"title\") after")]
    [Arguments("![a](a.png \"one (1) two\") after", "![a](https://dev.azure.com/o/_apis/x \"one (1) two\") after")]
    [Arguments("![a](a.png)\n\n![again](a.png)", "![a](https://dev.azure.com/o/_apis/x)\n\n![again](https://dev.azure.com/o/_apis/x)")]
    [Arguments("[![a](a.png)](https://example.com)", "[![a](https://dev.azure.com/o/_apis/x)](https://example.com)")]
    [Arguments("| x |\n|---|\n| ![a](a.png) |", "| x |\n|---|\n| ![a](https://dev.azure.com/o/_apis/x) |")]
    [Arguments("`![a](a.png)`", "`![a](a.png)`")]
    [Arguments("```\n![a](a.png)\n```", "```\n![a](a.png)\n```")]
    [Arguments("    ![a](a.png)", "    ![a](a.png)")]
    [Arguments("[a](a.png)", "[a](a.png)")]
    [Arguments("\\![a](a.png)", "\\![a](a.png)")]
    [Arguments("a.png", "a.png")]
    [Arguments("![a](a.png.exe)", "![a](a.png.exe)")]
    [Arguments("![a](dir/a.png)", "![a](dir/a.png)")]
    [Arguments("`x` ![a](a.png) `![a](a.png)`", "`x` ![a](https://dev.azure.com/o/_apis/x) `![a](a.png)`")]
    public async Task An_address_goes_only_where_an_image_is_shown(string text, string expected) =>
        await Assert.That(ImagePlaces.Replace(text, _address)).IsEqualTo(expected);

    [Test]
    [Arguments("One\n\n![a](a.png)\n\nTwo", "One\n\n\nTwo")]
    [Arguments("One\r\n![a](a.png)\r\nTwo", "One\r\nTwo")]
    [Arguments("One ![a](a.png) two", "One  two")]
    [Arguments("![a](a.png)", "")]
    [Arguments("One ![a](a.png \"one (1) two\") two", "One  two")]
    [Arguments("One ![a](a.png 'a \\') b') two", "One  two")]
    [Arguments("One ![a](a.png (title)) two", "One  two")]
    [Arguments("One\n![a](a.png \"(1)\")\nTwo", "One\nTwo")]
    public async Task Taking_an_image_away_takes_its_line_when_it_is_alone_on_it(string text, string expected)
    {
        var (start, length) = ImagePlaces.ToRemove(text, ImagePlaces.Find(text, ["a.png"])[0]);
        await Assert.That(text.Remove(start, length)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("![a](a.png) ![b](b.png) ![b](b.png)", "b.png")]
    [Arguments("`![b](b.png)` [c](c.png) ![d](dir/d.png) ![e](https://example.com/e.png) ![f](f.txt)", "")]
    public async Task A_file_named_that_is_not_in_the_list_is_found(string text, string others) =>
        await Assert.That(string.Join(',', ImagePlaces.Others(text, ["a.png"]))).IsEqualTo(others);

    [Test]
    public async Task Names_that_are_not_in_the_list_are_not_found()
    {
        await Assert.That(ImagePlaces.Find("![b](b.png)", ["a.png"])).IsEmpty();
        await Assert.That(ImagePlaces.Find(null, ["a.png"])).IsEmpty();
        await Assert.That(ImagePlaces.Find("![A](A.png)", ["a.png"])).IsEmpty();
    }
}
