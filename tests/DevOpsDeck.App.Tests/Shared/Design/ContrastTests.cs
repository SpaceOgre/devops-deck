using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Shared.Design;

public class ContrastTests
{
    [Test]
    public async Task Black_on_white_is_21()
    {
        await Assert.That(Contrast.Ratio("#000000", "#FFFFFF")).IsEqualTo(21.0).Within(0.001);
    }

    [Test]
    public async Task A_colour_on_itself_is_1()
    {
        await Assert.That(Contrast.Ratio("#5B5FD6", "#5B5FD6")).IsEqualTo(1.0).Within(0.001);
    }

    [Test]
    public async Task Is_symmetric()
    {
        await Assert.That(Contrast.Ratio("#E8E9EC", "#111214")).IsEqualTo(Contrast.Ratio("#111214", "#E8E9EC"));
    }

    [Test]
    public async Task Matches_known_values()
    {
        // #767676 on white is the classic "just passes AA" grey (4.54:1); #777777 just fails (4.48:1).
        await Assert.That(Contrast.Ratio("#767676", "#FFFFFF")).IsEqualTo(4.54).Within(0.01);
        await Assert.That(Contrast.Ratio("#777777", "#FFFFFF")).IsEqualTo(4.48).Within(0.01);
    }

    [Test]
    public async Task Reads_opaque_argb_and_rejects_translucent_colours()
    {
        await Assert.That(Contrast.ParseHex("#FF102030")).IsEqualTo(((byte)0x10, (byte)0x20, (byte)0x30));
        await Assert.That(() => Contrast.ParseHex("#99000000")).Throws<FormatException>();
        await Assert.That(() => Contrast.ParseHex("#12345")).Throws<FormatException>();
    }
}
