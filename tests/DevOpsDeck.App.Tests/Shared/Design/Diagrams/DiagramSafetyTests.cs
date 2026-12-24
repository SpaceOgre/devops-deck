using System.Text;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// That a diagram's text, which anyone may have written, gives lines and words and nothing else: no address, no picture, no
/// script, no file. What the reader of the library's output does not know refuses the diagram.
/// </summary>
public sealed class DiagramSafetyTests
{
    private const string Host = "https://outside.example.test";

    [Test]
    [Arguments("flowchart TD\nA[\"<img src='https://outside.example.test/a.png'>\"] --> B")]
    [Arguments("flowchart TD\nA[\"<script>alert(1)</script>\"] --> B")]
    [Arguments("flowchart TD\nA[\"<a href='https://outside.example.test'>x</a>\"] --> B")]
    [Arguments("flowchart TD\nA --> B\nclick A \"https://outside.example.test\" _blank")]
    [Arguments("flowchart TD\nA --> B\nclick A href \"javascript:alert(1)\"")]
    [Arguments("flowchart TD\nA --> B\nclick A call run()")]
    [Arguments("flowchart TD\nA --> B\nstyle A fill:url(https://outside.example.test/a.svg)")]
    [Arguments("flowchart TD\nA --> B\nclassDef x fill:url(https://outside.example.test/a.svg)\nclass A x")]
    [Arguments("flowchart TD\nA@{ img: \"https://outside.example.test/a.png\", label: \"x\" } --> B")]
    [Arguments("flowchart TD\nA[\"![x](https://outside.example.test/a.png)\"] --> B")]
    [Arguments("%%{init: {\"themeCSS\": \"@import url(https://outside.example.test/a.css);\"}}%%\nflowchart TD\nA --> B")]
    [Arguments("%%{init: {\"fontFamily\": \"url(https://outside.example.test/a.woff)\"}}%%\nflowchart TD\nA --> B")]
    [Arguments("---\nconfig:\n  themeCSS: \"@import url(https://outside.example.test/a.css);\"\n---\nflowchart TD\nA --> B")]
    [Arguments("sequenceDiagram\nA->>B: x\nlink A: Docs @ https://outside.example.test")]
    [Arguments("classDiagram\nclass A\nlink A \"https://outside.example.test\"")]
    [Arguments("gantt\nx :a, 2026-01-05, 5d\nclick a href \"https://outside.example.test\"")]
    [Arguments("<!DOCTYPE svg SYSTEM \"file:///c:/windows/win.ini\">\nflowchart TD\nA --> B")]
    [Arguments("flowchart TD\nA[\"&xxe;\"] --> B")]
    [Arguments("flowchart TD\nA[\"</text><image href='https://outside.example.test/a.png'/><text>\"] --> B")]
    public async Task An_unsafe_text_is_drawn_as_harmless_words_or_not_at_all(string text)
    {
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.Picture is null).IsEqualTo(drawn.WhyNot is not null);

        // A shape is a line with colours or words: neither can hold an address that is asked for.
        foreach (var shape in drawn.Picture?.Shapes ?? [])
        {
            await Assert.That(shape is DiagramWords || shape is DiagramOutline { Data: var data } && !data.Contains(Host, StringComparison.Ordinal)).IsTrue();
        }
    }

    [Test]
    public async Task What_the_library_writes_is_read()
    {
        var (width, height, shapes) = Read("""<rect x="1" y="2" width="30" height="20" fill="#ffffff"/><text x="4" y="9" font-size="8" fill="#000000">One</text>""");

        await Assert.That((width, height, shapes.Count)).IsEqualTo((100d, 50d, 2));
    }

    [Test]
    [Arguments("""<image href="https://outside.example.test/a.png"/>""")]
    [Arguments("""<a href="https://outside.example.test"><text x="1" y="1">x</text></a>""")]
    [Arguments("""<use href="#x"/>""")]
    [Arguments("""<foreignObject><p>x</p></foreignObject>""")]
    [Arguments("""<script>alert(1)</script>""")]
    [Arguments("""<animate attributeName="x"/>""")]
    [Arguments("""<filter id="f"/>""")]
    [Arguments("""<rect width="1" height="1" onclick="alert(1)"/>""")]
    [Arguments("""<rect width="1" height="1" style="fill:url(https://outside.example.test/a.svg)"/>""")]
    [Arguments("""<rect width="1" height="1" fill="url(https://outside.example.test/a.svg)"/>""")]
    [Arguments("""<rect width="1" height="1" filter="url(#f)"/>""")]
    [Arguments("""<rect width="1" height="1" opacity="0"/>""")]
    [Arguments("""<rect width="1" height="1" fill="red"/>""")]
    [Arguments("""<rect width="NaN" height="1" fill="#ffffff"/>""")]
    [Arguments("""<g transform="rotate(5)"><rect width="1" height="1" fill="#ffffff"/></g>""")]
    [Arguments("""<text x="1" y="1" font-family="url(https://outside.example.test/a.woff)">x</text>""")]
    [Arguments("""<path d="M0,0 l5,5" stroke="#000000"/>""")]
    [Arguments("""<path d="M0,0 L5,5" stroke="#000000" marker-end="url(https://outside.example.test/#a)"/>""")]
    [Arguments("""<text x="1" y="1">&unknown;</text>""")]
    [Arguments("""<text x="1" y="1">not closed""")]
    public async Task What_the_reader_does_not_know_refuses_the_whole_diagram(string part) =>
        await Assert.That(() => Read(part)).Throws<DiagramNotDrawnException>().WithMessage(DiagramSvg.Unknown);

    // Read, it would be the words of the file, or ask the host.
    [Test]
    public async Task An_entity_names_no_file_and_no_host()
    {
        var file = Path.Combine(Path.GetTempPath(), $"devopsdeck-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(file, "secret");
        try
        {
            // Held by this test alone: a try to read it would fail in another way than the one asked for below.
            await using var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            foreach (var address in (string[])[new Uri(file).AbsoluteUri, Host + "/a.txt"])
            {
                var text = $"""<!DOCTYPE svg [<!ENTITY x SYSTEM "{address}">]><svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 9 9"><text x="1" y="1">&x;</text></svg>""";
                await Assert.That(() => DiagramSvg.Read(DiagramSvg.Load(new MemoryStream(Encoding.UTF8.GetBytes(text))), Diagrams.Colours)).Throws<DiagramNotDrawnException>();
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    [Arguments("#eeeeee", "#ffffff", true)]
    [Arguments("#111111", "#000000", true)]
    [Arguments("#444444", "#ffffff", false)]
    public async Task Words_that_cannot_be_read_on_what_is_behind_them_get_the_apps_colour(string words, string behind, bool isChanged)
    {
        var colours = Diagrams.Colours;
        var (_, _, shapes) = Read($"""<rect x="0" y="0" width="90" height="40" fill="{behind}"/><text x="10" y="20" font-size="12" fill="{words}">One</text>""");
        var shown = shapes.OfType<DiagramWords>().Single().Colour;

        await Assert.That($"#{shown.R:x2}{shown.G:x2}{shown.B:x2}" != words).IsEqualTo(isChanged);
        await Assert.That(!isChanged || shown == colours.Text || shown == colours.Background).IsTrue();
    }

    private static (double Width, double Height, List<DiagramShape> Shapes) Read(string parts)
    {
        var (width, height, shapes) = DiagramSvg.Read(DiagramSvg.Load(new MemoryStream(Encoding.UTF8.GetBytes($"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 50">{parts}</svg>"""))), Diagrams.Colours);
        return (width, height, [.. shapes.Select(s => s.Shape)]);
    }
}
