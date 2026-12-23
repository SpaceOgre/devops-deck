using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Tests.Shared.Design;

public class KeyHintParserTests
{
    [Test]
    public async Task Splits_on_plus()
    {
        await Assert.That(KeyHintParser.Split("Ctrl+Shift+P")).IsEquivalentTo(["Ctrl", "Shift", "P"]);
    }

    [Test]
    public async Task Keeps_a_plus_that_is_the_key()
    {
        await Assert.That(KeyHintParser.Split("Ctrl++")).IsEquivalentTo(["Ctrl", "+"]);
        await Assert.That(KeyHintParser.Split("+")).IsEquivalentTo(["+"]);
    }

    [Test]
    public async Task Single_keys_and_empty_input()
    {
        await Assert.That(KeyHintParser.Split("Enter")).IsEquivalentTo(["Enter"]);
        await Assert.That(KeyHintParser.Split(" ")).IsEmpty();
        await Assert.That(KeyHintParser.Split(null)).IsEmpty();
    }
}
