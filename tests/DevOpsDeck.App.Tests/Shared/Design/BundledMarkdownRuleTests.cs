using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// The rule for bundled pictures and the app's own links in Markdown (<see cref="MarkdownLinks.Transform"/>,
/// <see cref="BundledPictures"/>): only a help topic has them (<c>MarkdownView.Bundled</c>), only a plain file name in the
/// app's help resources is a picture, never a path on disk or an address, and a description, comment or work item text
/// (every view without <c>Bundled</c>) reaches neither.
/// </summary>
public partial class BundledMarkdownRuleTests
{
    private static readonly string[] _notPictureNames =
    [
        "../deploy-dialog.png", "..\\deploy-dialog.png", "pictures/deploy-dialog.png", "/deploy-dialog.png",
        "C:/Temp/deploy-dialog.png", "C:\\Temp\\deploy-dialog.png", "\\\\server\\share\\deploy-dialog.png",
        "file:///C:/Temp/deploy-dialog.png", "https://example.com/deploy-dialog.png", "devopsdeck-picture:deploy-dialog.png",
        "Deploy-Dialog.png", "deploy-dialog.PNG", "deploy-dialog.png?x=1", "deploy-dialog.png#a", "deploy_dialog.png",
        "deploy--dialog.png", "-deploy.png", "deploy-dialog.svg", "deploy-dialog", ".png", "%2e%2e/deploy-dialog.png",
        "deploy dialog.png", "", " deploy-dialog.png", "deploy-dialog.png\n", "deploy-dialog.png\r\n", "deploy-dialog.png ",
    ];

    [Test]
    public async Task Without_bundled_content_no_picture_name_or_app_link_survives()
    {
        // Every view of Azure DevOps text: a description, a comment, a work item's text.
        await Assert.That(MarkdownLinks.Transform("deploy-dialog.png", isImage: true, bundled: null)).IsNull();
        await Assert.That(MarkdownLinks.Transform("devopsdeck-picture:deploy-dialog.png", isImage: true, bundled: null)).IsNull();
        await Assert.That(MarkdownLinks.Transform("help:team-profile", isImage: false, bundled: null)).IsNull();
        await Assert.That(MarkdownLinks.Transform("place:settings-profile", isImage: false, bundled: null)).IsNull();
        await Assert.That(MarkdownLinks.AppLink("help:team-profile", null)).IsNull();

        // As before: an http(s) address stays, for links and images.
        await Assert.That(MarkdownLinks.Transform("https://example.com/a.png", isImage: true, bundled: null)).IsEqualTo("https://example.com/a.png");
        await Assert.That(MarkdownLinks.Transform("https://example.com/a", isImage: false, bundled: null)).IsEqualTo("https://example.com/a");
    }

    [Test]
    public async Task With_bundled_content_a_plain_name_is_a_picture_and_nothing_else_is()
    {
        var help = HelpLinks.Bundled;

        await Assert.That(MarkdownLinks.Transform("deploy-dialog.png", isImage: true, help)).IsEqualTo("devopsdeck-picture:deploy-dialog.png");
        foreach (var name in _notPictureNames)
        {
            await Assert.That(MarkdownLinks.Transform(name, isImage: true, help)).IsNull();
            await Assert.That(BundledPictures.IsName(name)).IsFalse();
            await Assert.That(help.OpenPicture(name)).IsNull();
        }

        // A picture's name as a link is not a link.
        await Assert.That(MarkdownLinks.Transform("deploy-dialog.png", isImage: false, help)).IsNull();
    }

    [Test]
    public async Task The_resolver_reads_only_its_own_scheme_with_a_plain_name()
    {
        await Assert.That(BundledPictures.NameOf(new Uri("devopsdeck-picture:deploy-dialog.png"))).IsEqualTo("deploy-dialog.png");
        await Assert.That(BundledPictures.NameOf(new Uri("devopsdeck-picture:../deploy-dialog.png"))).IsNull();
        await Assert.That(BundledPictures.NameOf(new Uri("devopsdeck-picture:C:/deploy-dialog.png"))).IsNull();
        await Assert.That(BundledPictures.NameOf(new Uri("file:///C:/deploy-dialog.png"))).IsNull();
        await Assert.That(BundledPictures.NameOf(new Uri("https://example.com/deploy-dialog.png"))).IsNull();
        await Assert.That(BundledPictures.NameOf(null)).IsNull();

        // A name the app ships opens; a well-formed name it does not ship opens nothing (never a file on disk).
        using var shipped = HelpTopics.OpenPicture("deploy-dialog.png");
        await Assert.That(shipped).IsNotNull();
        await Assert.That(HelpTopics.OpenPicture("not-shipped.png")).IsNull();
    }

    [Test]
    public async Task With_bundled_content_only_known_topics_and_places_are_app_links()
    {
        var help = HelpLinks.Bundled;

        await Assert.That(MarkdownLinks.Transform("help:team-profile", isImage: false, help)).IsEqualTo("help:team-profile");
        await Assert.That(MarkdownLinks.Transform("place:settings-profile-deployments", isImage: false, help)).IsEqualTo("place:settings-profile-deployments");
        await Assert.That(MarkdownLinks.Transform("help:no-such-topic", isImage: false, help)).IsNull();
        await Assert.That(MarkdownLinks.Transform("place:somewhere", isImage: false, help)).IsNull();
        await Assert.That(MarkdownLinks.Transform("file:///C:/Temp/a.txt", isImage: false, help)).IsNull();
        await Assert.That(MarkdownLinks.Transform("javascript:alert(1)", isImage: false, help)).IsNull();
        await Assert.That(MarkdownLinks.Transform("help:team-profile", isImage: true, help)).IsNull();

        // Nothing in a topic leads to the web: an http(s) link is plain text there.
        await Assert.That(MarkdownLinks.Transform("https://example.com/docs", isImage: false, help)).IsNull();
        await Assert.That(MarkdownLinks.Transform("http://example.com/docs", isImage: false, help)).IsNull();
    }

    [Test]
    public async Task Only_the_help_topic_view_sets_bundled_content()
    {
        var root = RepositoryRoot();
        var definition = Path.GetFullPath(Path.Combine(root, "src", "DevOpsDeck.App", "Shared", "Design", "Controls", "MarkdownView.cs"));
        var setters = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".axaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !IsBuildOutput(f))
            .Where(f => !string.Equals(Path.GetFullPath(f), definition, StringComparison.OrdinalIgnoreCase)) // where it is defined
            .Where(f => SetsBundled(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .ToList();

        await Assert.That(File.Exists(definition)).IsTrue();
        await Assert.That(setters).IsEquivalentTo(["src/DevOpsDeck.App/Features/Help/HelpTopicView.axaml"]);
    }

    [Test]
    public async Task The_guard_sees_every_way_of_setting_bundled_content()
    {
        string[] sets =
        [
            "<c:MarkdownView Bundled=\"{Binding Bundled}\" />",
            "<c:MarkdownView Bundled =\"{Binding Bundled}\" />",
            "<Setter Property=\"Bundled\" Value=\"{Binding X}\" />",
            "var view = new MarkdownView { Bundled = content };",
            "view.Bundled=content;",
            "view.SetValue(MarkdownView.BundledProperty, content);",
            "this[!MarkdownView.BundledProperty] = binding;",
        ];
        string[] doesNot =
        [
            "public IBundledMarkdown Bundled { get; } = HelpLinks.Bundled;",
            "if (view.Bundled == null) { }",
            "// Bundled pictures",
        ];

        foreach (var text in sets)
        {
            await Assert.That(SetsBundled(text)).IsTrue();
        }

        foreach (var text in doesNot)
        {
            await Assert.That(SetsBundled(text)).IsFalse();
        }
    }

    // An assignment (C# or XAML), a style setter, or any use of the property itself.
    private static bool SetsBundled(string text) => SetterPattern().IsMatch(text);

    [GeneratedRegex(@"\bBundled\s*=(?!=)|Property=""Bundled""|\bBundledProperty\b")]
    private static partial Regex SetterPattern();

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj");

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "DevOpsDeck.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found above the test's folder.");
    }
}
