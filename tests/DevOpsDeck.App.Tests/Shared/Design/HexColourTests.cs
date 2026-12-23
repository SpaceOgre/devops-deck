using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Shared.Design;

public class HexColourTests
{
    [Test]
    [Arguments("007acc", 0x00, 0x7a, 0xcc, 0xff)]
    [Arguments("#007ACC", 0x00, 0x7a, 0xcc, 0xff)]
    [Arguments(" ffffff ", 0xff, 0xff, 0xff, 0xff)]
    [Arguments("FF339933", 0x33, 0x99, 0x33, 0xff)]
    [Arguments("#80b2b2b2", 0xb2, 0xb2, 0xb2, 0x80)]
    public async Task Six_or_eight_hex_digits_read_with_or_without_a_hash(string text, int r, int g, int b, int a)
    {
        await Assert.That(HexColour.TryParse(text, out var colour)).IsTrue();
        await Assert.That(colour).IsEqualTo(new HexColour((byte)r, (byte)g, (byte)b, (byte)a));
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("#")]
    [Arguments("fff")]
    [Arguments("007acc0")]
    [Arguments("orange")]
    [Arguments("00 7acc")]
    [Arguments("##007acc")]
    [Arguments("0x7acc")]
    [Arguments("+07acc")]
    [Arguments("007acc00ff")]
    public async Task Anything_else_is_not_a_colour(string? text)
    {
        await Assert.That(HexColour.TryParse(text, out _)).IsFalse();
        await Assert.That(HexColour.Parse(text)).IsNull();
    }

    [Test]
    public async Task It_writes_itself_as_hex()
    {
        await Assert.That(new HexColour(0x00, 0x7a, 0xcc).ToString()).IsEqualTo("#007ACC");
        await Assert.That(new HexColour(0xb2, 0xb2, 0xb2, 0x80).ToString()).IsEqualTo("#80B2B2B2");
    }
}
