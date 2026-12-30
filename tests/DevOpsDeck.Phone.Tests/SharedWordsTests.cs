using System.Text.RegularExpressions;

namespace DevOpsDeck.Phone.Tests;

/// <summary>
/// No text of the code that both phone apps run names a system: the app says what its system is called
/// (<see cref="PhoneOs"/>) and why it cannot ask who you are (<see cref="CannotAsk"/>).
/// </summary>
public sealed partial class SharedWordsTests
{
    private static readonly string[] _folders = ["phone", "phone-ui"];

    // Each with why the text is only ever read on an Android phone.
    private static readonly Dictionary<string, string> _androidOnly = new(StringComparer.Ordinal)
    {
        ["phone/Links/LinkWords.cs"] = "shown only where the app takes links, which only the Android app says it does",
        ["phone/Storage/TokenStore.cs"] = "the store that Android's Keystore encrypts, which only the Android app makes",
        ["phone/Updates/PhoneUpdateWords.cs"] = "an answer to looking for a new version, which only a released Android app does",
    };

    [Test]
    public async Task No_text_that_both_apps_show_names_android()
    {
        var files = _folders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, folder), "*", SearchOption.AllDirectories))
            // The code and the XAML, which hold the texts; a project file names the apps that may see inside it.
            .Where(file => Path.GetExtension(file) is ".cs" or ".axaml")
            .ToList();
        var naming = files
            .Where(file => Texts(File.ReadAllText(file), file).Any(text => text.Contains("Android", StringComparison.OrdinalIgnoreCase)))
            .Select(file => Path.GetRelativePath(AppContext.BaseDirectory, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

        // More than a few of each, so that a folder which was not copied does not pass by having nothing in it.
        await Assert.That(files.Count(f => f.Contains($"{Path.DirectorySeparatorChar}phone{Path.DirectorySeparatorChar}", StringComparison.Ordinal))).IsGreaterThan(60);
        await Assert.That(files.Count(f => f.Contains($"{Path.DirectorySeparatorChar}phone-ui{Path.DirectorySeparatorChar}", StringComparison.Ordinal))).IsGreaterThan(60);
        await Assert.That(string.Join(", ", naming)).IsEqualTo(string.Join(", ", _androidOnly.Keys.Order(StringComparer.Ordinal)));
    }

    // The strings of C# and the attribute values and element texts of XAML, without comments.
    private static IEnumerable<string> Texts(string source, string file) => file.EndsWith(".cs", StringComparison.Ordinal)
        ? CSharpStrings().Matches(Comment().Replace(source, string.Empty)).Select(m => m.Value)
        : [.. XamlValues().Matches(XamlComment().Replace(source, string.Empty)).Select(m => m.Value)];

    [GeneratedRegex("^\\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex Comment();

    [GeneratedRegex("\"(?:\\\\.|[^\"\\\\\\n])*\"")]
    private static partial Regex CSharpStrings();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XamlComment();

    [GeneratedRegex("\"[^\"]*\"|>[^<]+<")]
    private static partial Regex XamlValues();
}
