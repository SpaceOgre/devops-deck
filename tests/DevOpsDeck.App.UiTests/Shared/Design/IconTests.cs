using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// The icon set (<c>Icons.axaml</c>) as the design system states it: every icon is drawn inside 1.5..14.5 of its 16 px
/// grid (so its 1.5 px stroke stays inside the box), every page names an icon that exists, no two rail pages share a
/// drawing, a kind's side pane tab shows its rail page's icon (a pipeline run the Pipelines page's), no code
/// spells a kind's icon key but <c>KindIcons</c>, and the gallery's Icons section shows each rail page's icon in its rail row.
/// </summary>
public partial class IconTests
{
    private const double Low = 1.5;
    private const double High = 14.5;

    [Test]
    public async Task Every_icon_is_drawn_inside_its_grid()
    {
        var outside = await HeadlessApp.RunAsync(() =>
        {
            var found = new List<string>();
            foreach (var key in IconKeys())
            {
                if (Geometry(key) is not { } geometry)
                {
                    found.Add($"{key} is not a geometry the app can find");
                    continue;
                }

                var box = geometry.Bounds;
                if (box.Left < Low - 0.001 || box.Top < Low - 0.001 || box.Right > High + 0.001 || box.Bottom > High + 0.001)
                {
                    found.Add($"{key}: {box}");
                }
            }

            return Task.FromResult(found);
        });

        await Assert.That(outside).IsEmpty();
    }

    [Test]
    public async Task Every_page_names_an_icon_of_the_set_and_no_two_rail_pages_share_one()
    {
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var pages = builder.Registry.Pages;
        var keys = IconKeys().ToHashSet(StringComparer.Ordinal);
        var data = IconData();

        var missing = pages.Where(p => !keys.Contains(p.IconKey)).Select(p => $"{p.Key}: {p.IconKey}").ToList();
        var shared = pages.Where(p => p.Placement != RailPlacement.None)
            .GroupBy(p => data.GetValueOrDefault(p.IconKey, p.IconKey))
            .Where(g => g.Count() > 1)
            .Select(g => string.Join(", ", g.Select(p => p.Key)))
            .ToList();

        await Assert.That(missing).IsEmpty();
        await Assert.That(shared).IsEmpty();
        await Assert.That(pages.Count(p => p.Placement != RailPlacement.None)).IsGreaterThanOrEqualTo(8);
    }

    [Test]
    public async Task A_kind_shows_its_rail_page_icon_in_its_side_pane_tab()
    {
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        string Page(string key) => builder.Registry.Pages.Single(p => p.Key == key).IconKey;
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var run = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
        using var pullRequest = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        using var approval = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a132"), fixtures.Connection, test.Services);

        // The same resource, not only the same key: the rail's Pipelines icon is the run tab's drawing.
        var (rail, tab) = await HeadlessApp.RunAsync(() => Task.FromResult((Geometry(Page("pipelines")), Geometry(run.IconKey))));
        await Assert.That(rail).IsNotNull();
        await Assert.That(ReferenceEquals(rail, tab)).IsTrue();

        await Assert.That(run.IconKey).IsEqualTo(Page("pipelines"));
        await Assert.That(pullRequest.IconKey).IsEqualTo(Page(PullRequestsFeature.PageKey));
        await Assert.That(approval.IconKey).IsEqualTo(Page("deployments"));
    }

    // Every tab kind of the side pane names its kind's one icon: the rail page's where the kind has one, else its own.
    [Test]
    public async Task Every_side_pane_tab_kind_names_its_kind_icon()
    {
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        string Page(string key) => builder.Registry.Pages.Single(p => p.Key == key).IconKey;
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var run = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
        using var pullRequest = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        using var approval = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a132"), fixtures.Connection, test.Services);
        using var workItem = new WorkItemItemTab(4150, fixtures.Connection, test.Services);
        using var wiki = new WikiPageItemTab(new WikiLink("Sample-Project.wiki", "/Welcome", null, null, null), fixtures.Connection, test.Services);
        using var help = new HelpTopicTab(HelpTopics.All[0], test.Services, null);

        var named = new (string Tab, string Icon, string Expected)[]
        {
            ("pipeline run", run.IconKey, KindIcons.PipelineRun),
            ("pull request", pullRequest.IconKey, KindIcons.PullRequest),
            ("approval", approval.IconKey, KindIcons.Approval),
            ("work item", workItem.IconKey, KindIcons.WorkItem),
            ("help", help.IconKey, KindIcons.Help),
            ("Pipelines page", Page("pipelines"), KindIcons.Pipelines),
            ("Pull requests page", Page(PullRequestsFeature.PageKey), KindIcons.PullRequest),
            ("Deployments page", Page("deployments"), KindIcons.Deployment),
            ("wiki page", wiki.IconKey, KindIcons.Wiki),
            ("Wiki page", Page("wiki"), KindIcons.Wiki),
            ("Releases page", Page("releases"), KindIcons.Release),
            ("Settings page", Page(MainWindowViewModel.SettingsPage), KindIcons.Settings),
        };
        var wrong = named.Where(n => n.Icon != n.Expected).Select(n => $"{n.Tab}: {n.Icon}, not {n.Expected}").ToList();

        await Assert.That(wrong).IsEmpty();
        await Assert.That(KindIcons.PipelineRun).IsEqualTo(KindIcons.Pipelines);
        await Assert.That(KindIcons.Approval).IsEqualTo(KindIcons.Deployment);
    }

    // A mistyped key in KindIcons would show no icon at all: each must be a geometry the app finds, in both themes.
    [Test]
    public async Task Every_kind_icon_is_a_geometry_in_both_themes()
    {
        var keys = typeof(KindIcons).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (f.Name, Key: (string)f.GetRawConstantValue()!))
            .ToList();
        var missing = await HeadlessApp.RunAsync(() => Task.FromResult(keys
            .SelectMany(k => new[] { ThemeVariant.Light, ThemeVariant.Dark }.Select(theme => (k.Name, k.Key, theme)))
            .Where(k => !(Application.Current!.TryGetResource(k.Key, k.theme, out var value) && value is Geometry))
            .Select(k => $"KindIcons.{k.Name} ({k.Key}) in {k.theme}")
            .ToList()));

        await Assert.That(keys.Count).IsGreaterThanOrEqualTo(10);
        await Assert.That(missing).IsEmpty();
    }

    // Views name icons with StaticResource (or IconKey="..."), code through KindIcons: every Icon.X either names must be an
    // icon of the set, so a removed key (the run's old Icon.Pipeline) or a typo fails here, not as a blank in the app.
    [Test]
    public async Task Every_icon_a_view_or_code_names_is_in_the_set()
    {
        var keys = IconKeys().ToHashSet(StringComparer.Ordinal);
        var root = RepositoryRoot();
        var unknown = SourceFiles("*.axaml").Concat(SourceFiles("*.cs"))
            .Where(f => Path.GetFileName(f) != "Icons.axaml")
            .SelectMany(f => NamedIcon().Matches(File.ReadAllText(f))
                .Select(m => m.Groups[1].Value)
                .Where(k => !keys.Contains(k))
                .Select(k => $"{Path.GetRelativePath(root, f)}: {k}"))
            .Distinct()
            .ToList();

        await Assert.That(unknown).IsEmpty();
    }

    [Test]
    public async Task No_code_spells_a_kind_icon_but_KindIcons()
    {
        // One source per kind (KindIcons), so a kind cannot keep an older drawing than its rail page in one place.
        var root = RepositoryRoot();
        var spelled = SourceFiles("*.cs")
            .Where(f => Path.GetFileName(f) != "KindIcons.cs")
            .SelectMany(f => KindIconLiteral().Matches(File.ReadAllText(f)).Select(m => $"{Path.GetRelativePath(root, f)}: {m.Value}"))
            .ToList();

        await Assert.That(spelled).IsEmpty();
    }

    [Test]
    public async Task The_gallery_shows_every_rail_icon_in_its_rail_row()
    {
        var gallery = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shared", "Design", "Gallery", "GalleryView.axaml"));
        var start = gallery.IndexOf("x:Name=\"RailIcons\"", StringComparison.Ordinal);
        await Assert.That(start).IsGreaterThan(0);
        var row = gallery[start..gallery.IndexOf("</StackPanel>", start, StringComparison.Ordinal)];
        var shown = RailRowIcon().Matches(row).Select(m => m.Groups[1].Value).ToList();

        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var rail = builder.Registry.Pages.Where(p => p.Placement != RailPlacement.None).Select(p => p.IconKey).ToList();

        await Assert.That(shown).IsEquivalentTo(rail);
    }

    private static string RepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "DevOpsDeck.slnx")))
        {
            root = root.Parent;
        }

        return root?.FullName ?? throw new InvalidOperationException($"No DevOpsDeck.slnx above {AppContext.BaseDirectory}.");
    }

    // The app's own source files of a pattern (the app and Core), without the build's output.
    private static IEnumerable<string> SourceFiles(string pattern) =>
        AppSources.Folders().SelectMany(folder => Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static IEnumerable<string> IconKeys()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return Icons().Root!.Elements().Select(e => (string?)e.Attribute(x + "Key")).OfType<string>();
    }

    private static Dictionary<string, string> IconData()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return Icons().Root!.Elements().ToDictionary(e => (string)e.Attribute(x + "Key")!, e => e.Value.Trim(), StringComparer.Ordinal);
    }

    private static XDocument Icons() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Shared", "Design", "Icons.axaml"));

    private static Geometry? Geometry(string key) =>
        Application.Current!.TryGetResource(key, null, out var value) ? value as Geometry : null;

    [GeneratedRegex(@"\{StaticResource (Icon\.[A-Za-z]+)\}")]
    private static partial Regex RailRowIcon();

    [GeneratedRegex(@"""Icon\.(Home|PullRequest|MergeQueue|Sprint|Release|Pipelines?|Deployment|WorkItem|Settings|Help)""")]
    private static partial Regex KindIconLiteral();

    // An icon key as a view or code names it: {StaticResource Icon.X}, IconKey="Icon.X" or "Icon.X" in code.
    [GeneratedRegex(@"(?:StaticResource |IconKey=""|"")(Icon\.[A-Za-z]+)\b")]
    private static partial Regex NamedIcon();
}
