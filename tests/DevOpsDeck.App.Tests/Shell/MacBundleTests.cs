using System.Buffers.Binary;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// What tools/macos/make-app.sh puts in the app bundle, read back here as no Mac checks it: the committed AppIcon.icns,
/// which tools/app-icon/make_icon.py writes itself, and the Info.plist.
/// </summary>
public class MacBundleTests
{
    private static readonly byte[] _pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Test]
    public async Task The_mac_icon_holds_a_png_of_the_right_size_for_every_size_macos_asks_for()
    {
        var icns = await File.ReadAllBytesAsync(Path.Combine(AppSources.Root(), "src", "DevOpsDeck.App", "Assets", "AppIcon.icns"));

        await Assert.That(Encoding.ASCII.GetString(icns, 0, 4)).IsEqualTo("icns");
        await Assert.That(Number(icns, 4)).IsEqualTo(icns.Length);

        var entries = new List<string>();
        var at = 8;
        while (at < icns.Length)
        {
            var type = Encoding.ASCII.GetString(icns, at, 4);
            var length = Number(icns, at + 4);
            await Assert.That(length).IsBetween(8 + 24, icns.Length - at).Because(type);
            await Assert.That(icns.AsSpan(at + 8, 8).SequenceEqual(_pngSignature)).IsTrue().Because(type);

            // The PNG's width and height, in its first chunk (IHDR).
            entries.Add($"{type} {Number(icns, at + 8 + 16)}x{Number(icns, at + 8 + 20)}");
            at += length;
        }

        await Assert.That(entries).IsEquivalentTo(
            [
                "icp4 16x16", "ic11 32x32", "icp5 32x32", "ic12 64x64", "ic07 128x128",
                "ic13 256x256", "ic08 256x256", "ic14 512x512", "ic09 512x512", "ic10 1024x1024",
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_info_plist_is_xml_that_names_the_program_the_icon_and_the_oldest_macos()
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(Path.Combine(AppSources.Root(), "tools", "macos", "Info.plist"), settings);
        var items = XDocument.Load(reader).Root!.Element("dict")!.Elements().ToList();
        var values = items.Chunk(2).ToDictionary(
            pair => pair[0].Value,
            pair => pair[1].Name.LocalName == "string" ? pair[1].Value : pair[1].Name.LocalName,
            StringComparer.Ordinal);

        await Assert.That(values["CFBundleExecutable"]).IsEqualTo(typeof(Program).Assembly.GetName().Name);
        await Assert.That(values["CFBundleIconFile"]).IsEqualTo("AppIcon");
        await Assert.That(values["CFBundleIdentifier"]).IsEqualTo("app.devopsdeck.desktop");
        await Assert.That(values["CFBundleShortVersionString"]).IsEqualTo("@VERSION@");
        await Assert.That(values["CFBundleVersion"]).IsEqualTo("@VERSION@");
        await Assert.That(values["LSMinimumSystemVersion"]).IsEqualTo("14.0");
        await Assert.That(values["NSHighResolutionCapable"]).IsEqualTo("true");
    }

    private static int Number(byte[] bytes, int at) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at, 4));
}
