using System.Reflection;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.CodeHealth;

/// <summary>Rule 10 of <c>docs/agents/code-health.md</c>: the guides name what exists, link to it, and stay short enough to be read.</summary>
public sealed partial class GuideTests
{
    private const int MaxGuideWords = 8000;
    private const int MaxSectionWords = 1500;

    // The guides and sections over the limit, by today's words rounded up to the next hundred. They only shrink.
    private static readonly Dictionary<string, int> _longGuides = new()
    {
        ["deployments-releases.md"] = 11000,
        ["quirks.md"] = 12300,
        ["shell-and-panes.md"] = 14000,
        ["work-items-sprints.md"] = 15500,
    };

    private static readonly Dictionary<string, int> _longSections = new()
    {
        ["actions.md#Actions"] = 2400,
        ["actions.md#Direct actions"] = 2300,
        ["deployments-releases.md#Shown before a read says it"] = 2000,
        ["deployments-releases.md#Deploy, Redeploy and Roll back"] = 2200,
        ["deployments-releases.md#Release rules"] = 2600,
        ["deployments-releases.md#Releases page"] = 2100,
        ["design-system.md#Rules"] = 2800,
        ["home-connect-settings.md#Settings › Team profile"] = 3400,
        ["markdown.md#Markdown"] = 3700,
        ["merge-queue.md#The page"] = 2000,
        ["people-notifications.md#Avatars"] = 2600,
        ["people-notifications.md#Notifications"] = 1900,
        ["quirks.md#Quirks found"] = 12200,
        ["running-and-screenshots.md#Fixture mode and app arguments"] = 1800,
        ["running-and-screenshots.md#Action names"] = 3800,
        ["shell-and-panes.md#Shell"] = 2200,
        ["shell-and-panes.md#Pane focus and keys"] = 2100,
        ["shell-and-panes.md#Page views"] = 2000,
        ["shell-and-panes.md#Keeping up"] = 4700,
        ["work-items-sprints.md#Backlog view"] = 1600,
        ["work-items-sprints.md#Work items"] = 4600,
        ["work-items-sprints.md#Environments of a work item"] = 3900,
    };

    // First parts of a name in backticks that are not this repository's: .NET, Avalonia, MarkView, Azure DevOps' fields and enums.
    private static readonly string[] _foreign =
    [
        "Activator", "AutomationProperties", "Avalonia", "Checkpoint", "Custom", "DevOpsDeck", "DockPanel", "FakeTimeProvider", "FileInfo", "IDualThemeCodeHighlighter", "MarkdownSelection", "Microsoft",
        "NavigationMethod", "Path", "PipeOptions", "System", "Task", "TestHttpClientBase", "ToastNotifier", "Type", "Window", "WindowClosingEventArgs",
    ];

    [Test]
    public async Task A_guide_and_its_sections_stay_within_the_word_limits()
    {
        List<string> wrong = [];
        foreach (var guide in Guides())
        {
            Check(guide.Name, Words(guide.Text), MaxGuideWords, _longGuides, wrong);
            foreach (var (heading, text) in Sections(guide.Text))
            {
                Check($"{guide.Name}#{heading}", Words(text), MaxSectionWords, _longSections, wrong);
            }
        }

        CodeHealthTests.FailOn(wrong);
    }

    /// <summary>
    /// <c>Type.Member</c> in backticks is a member of that type, and a design token's name is a key of the design system. A
    /// name whose first part is neither fails too, unless it is one of <see cref="_foreign"/>.
    /// </summary>
    [Test]
    public async Task What_a_guide_names_exists()
    {
        Assembly[] assemblies = [.. AppSources.Assemblies, typeof(AdoApiException).Assembly, typeof(GuideTests).Assembly];
        var types = assemblies.SelectMany(a => a.GetTypes()).ToLookup(t => t.Name.Split('`')[0], StringComparer.Ordinal);
        var declared = AppSources.Files("src", ".cs").Concat(AppSources.Files("tests", ".cs")).SelectMany(f => TypeDeclared().Matches(f.Text).Select(m => (Name: m.Groups["name"].Value, f.Text)))
            .ToLookup(t => t.Name, t => t.Text, StringComparer.Ordinal);
        var tokens = AppSources.Files("src/DevOpsDeck.App", ".axaml").SelectMany(f => KeyDeclared().Matches(f.Text)).Select(m => m.Groups["key"].Value).ToHashSet(StringComparer.Ordinal);
        var families = tokens.Where(t => t.Contains('.', StringComparison.Ordinal)).Select(t => t.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
        List<string> missing = [];
        foreach (var guide in Guides())
        {
            foreach (var name in NameInBackticks().Matches(guide.Text).Select(m => m.Groups["name"].Value).Distinct())
            {
                var parts = name.Split('.');
                var exists = _foreign.Contains(parts[0], StringComparer.Ordinal)
                    || parts[0].StartsWith("Xxx", StringComparison.Ordinal)
                    || (types.Contains(parts[0]) && types[parts[0]].Any(t => HasMember(t, parts[1])))
                    || declared[parts[0]].Any(t => t.Contains(parts[1], StringComparison.Ordinal))
                    || (families.Contains(parts[0]) && (tokens.Contains(name) || tokens.Any(t => t.StartsWith(name + ".", StringComparison.Ordinal))));
                if (!exists)
                {
                    missing.Add($"{guide.Name}: {name}");
                }
            }
        }

        CodeHealthTests.FailOn(missing);
    }

    [Test]
    public async Task Every_link_between_the_guides_opens_a_file_and_a_heading()
    {
        List<string> broken = [];
        foreach (var guide in Guides())
        {
            foreach (Match link in Link().Matches(InlineCode().Replace(guide.Text, "")))
            {
                var href = link.Groups["href"].Value;
                if (href.Contains(':', StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = href.Split('#');
                var target = parts[0].Length == 0 ? guide.File : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(guide.File)!, parts[0]));
                if (!Path.Exists(target))
                {
                    broken.Add($"{guide.Name}: no file {href}");
                }
                else if (parts.Length > 1 && !Anchors(await File.ReadAllTextAsync(target)).Contains(parts[1]))
                {
                    broken.Add($"{guide.Name}: no heading {href}");
                }
            }
        }

        CodeHealthTests.FailOn(broken);
    }

    [Test]
    public async Task Every_guide_is_in_the_index_of_the_root_guide()
    {
        var index = Guides().Single(g => g.Name == "AGENTS.md").Text;

        await Assert.That(Guides().Select(g => g.Name).Where(n => n != "AGENTS.md" && !index.Contains($"(docs/agents/{n})", StringComparison.Ordinal))).IsEmpty();
    }

    private static List<(string Name, string File, string Text)> Guides() =>
    [
        .. new[] { Path.Combine(AppSources.Root(), "AGENTS.md") }
            .Concat(Directory.EnumerateFiles(Path.Combine(AppSources.Root(), "docs", "agents"), "*.md").Order(StringComparer.Ordinal))
            .Select(f => (Path.GetFileName(f), f, File.ReadAllText(f).ReplaceLineEndings("\n"))),
    ];

    private static void Check(string name, int words, int limit, Dictionary<string, int> longer, List<string> wrong)
    {
        var allowed = longer.GetValueOrDefault(name, limit);
        if (words > allowed)
        {
            wrong.Add($"{name}: {words} words, at most {allowed}. Cut what the code or a test says, or split it");
        }
        else if (allowed > limit && words <= allowed - 100)
        {
            wrong.Add($"{name}: {words} words now. {(words <= limit ? "Take it off the list" : $"Set its number to {(words + 99) / 100 * 100}")}");
        }
    }

    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    // Each heading with the text up to the next one, of any level: what an agent reads who follows a link to it.
    private static IEnumerable<(string Heading, string Text)> Sections(string text)
    {
        var headings = Heading().Matches(WithoutCode(text)).ToList();
        for (var i = 0; i < headings.Count; i++)
        {
            var end = i + 1 < headings.Count ? headings[i + 1].Index : text.Length;
            yield return (headings[i].Groups["title"].Value.Trim(), text[headings[i].Index..end]);
        }
    }

    // GitHub's rule: lower case, punctuation dropped, spaces to dashes, a repeated heading gets -1, -2 and so on.
    private static HashSet<string> Anchors(string text)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match heading in Heading().Matches(WithoutCode(text.ReplaceLineEndings("\n"))))
        {
            var anchor = Punctuation().Replace(heading.Groups["title"].Value.Trim().ToLowerInvariant(), "").Replace(' ', '-');
            var name = anchor;
            for (var n = 1; !found.Add(name); n++)
            {
                name = $"{anchor}-{n}";
            }
        }

        return found;
    }

    // Code blocks blanked out, every other character where it was.
    private static string WithoutCode(string text) => CodeBlock().Replace(text, m => new string(' ', m.Length));

    // "Set": an attached property, written in a view as Type.Name.
    private static bool HasMember(Type type, string name)
    {
        for (var up = type; up is not null; up = up.BaseType)
        {
            if (up.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Any(m => m.Name == name || m.Name == "Set" + name))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"^#{1,6} (?<title>.*)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^```.*?^```", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"[^\w\- ]", RegexOptions.CultureInvariant)]
    private static partial Regex Punctuation();

    [GeneratedRegex(@"`[^`\n]*`", RegexOptions.CultureInvariant)]
    private static partial Regex InlineCode();

    [GeneratedRegex(@"\[[^\]]*\]\((?<href>[^)\s]+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    [GeneratedRegex(@"`(?<name>[A-Z]\w+(?:\.[A-Z]\w+)+)(?:\(\))?`", RegexOptions.CultureInvariant)]
    private static partial Regex NameInBackticks();

    [GeneratedRegex(@"\b(?:class|struct|record|interface|enum) (?<name>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex TypeDeclared();

    [GeneratedRegex(@"x:Key=""(?<key>[\w.]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex KeyDeclared();
}
