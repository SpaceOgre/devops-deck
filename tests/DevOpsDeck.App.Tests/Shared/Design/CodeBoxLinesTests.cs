using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>The CodeBox's line arithmetic: how many line numbers it shows and where a line starts (the caret's place).</summary>
public class CodeBoxLinesTests
{
    [Test]
    public async Task Lines_are_counted_as_an_editor_numbers_them()
    {
        await Assert.That(CodeBox.CountLines(null)).IsEqualTo(1);
        await Assert.That(CodeBox.CountLines(string.Empty)).IsEqualTo(1);
        await Assert.That(CodeBox.CountLines("{")).IsEqualTo(1);
        await Assert.That(CodeBox.CountLines("{\n}")).IsEqualTo(2);
        await Assert.That(CodeBox.CountLines("{\n}\n")).IsEqualTo(3);
        await Assert.That(CodeBox.CountLines("{\r\n  \"a\": 1\r\n}")).IsEqualTo(3);
    }

    [Test]
    public async Task A_line_starts_after_the_new_line_before_it()
    {
        const string text = "{\n  \"name\": \"x\",\n  \"team\": \"y\"\n}\n";

        await Assert.That(CodeBox.LineStart(text, 1)).IsEqualTo(0);
        await Assert.That(CodeBox.LineStart(text, 2)).IsEqualTo(2);
        await Assert.That(text[CodeBox.LineStart(text, 3)..]).StartsWith("  \"team\"");
        await Assert.That(CodeBox.LineStart(text, 0)).IsEqualTo(0);
        await Assert.That(CodeBox.LineStart(null, 4)).IsEqualTo(0);
        await Assert.That(CodeBox.LineStart(text, 99)).IsEqualTo(text.Length);
    }
}
