using System.ComponentModel;
using System.Xml.Linq;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The palette's groups with every slice on the default fixtures: the just-opened view of a selection and of two
/// subjects, an icon on every row of every page, and the items opened beside lately (order, duplicates, cap, a
/// connection change, nothing on disk or in the log).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PaletteGroupsTests
{
    [Test]
    public async Task With_a_pull_request_selected_its_main_actions_come_first_and_the_pages_not_shown_after()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        await Select4821(shell);

        shell.OpenPalette();

        var rows = Lines(shell);
        // !4821 is a draft, so Set auto-complete (a main action) is not offered for it.
        await Assert.That(rows.Take(4)).IsEquivalentTo(
            ["# Selected: !4821 " + Title(shell), "Approve", "New comment", "All actions on !4821…"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var goTo = rows.IndexOf("# Go to");
        await Assert.That(goTo).IsGreaterThan(0);
        await Assert.That(rows.Skip(goTo)).DoesNotContain("Pull requests");
        await Assert.That(rows[goTo + 4]).IsEqualTo("All pages…");
        await Assert.That(rows[^1]).IsEqualTo(PaletteLayout.AllCommandsTitle);
    }

    [Test]
    public async Task A_pull_request_that_can_have_auto_complete_has_it_as_the_third_main_action()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        await Assert.That(shell.StartAction("select-pull-request:4830")).IsTrue();
        await shell.WhenIdleAsync();

        shell.OpenPalette();

        await Assert.That(Lines(shell).Skip(1).Take(3)).IsEquivalentTo(["Approve", "New comment", "Set auto-complete"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_page_visited_last_is_the_first_to_go_to()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        shell.NavigateTo("settings");
        shell.NavigateTo(PullRequestsFeature.PageKey);
        await shell.WhenIdleAsync();

        shell.OpenPalette();

        var rows = Lines(shell);
        await Assert.That(rows[rows.IndexOf("# Go to") + 1]).IsEqualTo("Settings");
    }

    [Test]
    public async Task With_a_tab_beside_both_subjects_have_a_group_the_focused_one_first()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        await Select4821(shell);
        await shell.OpenBeside(new ItemRef("workitem", "4150"))!.Loaded;

        shell.OpenPalette();

        var headings = Lines(shell).Where(l => l.StartsWith('#')).ToList();
        await Assert.That(headings[0]).StartsWith("# Side pane: Task 4150 ");
        await Assert.That(headings[1]).StartsWith("# Selected: !4821 ");
        // Both are subjects, so neither is listed as recent.
        await Assert.That(headings).DoesNotContain("# Recent");

        shell.Palette.Close();
        shell.Panes.Focus(Pane.List);
        shell.OpenPalette();
        await Assert.That(Lines(shell)[0]).StartsWith("# Selected: !4821 ");
    }

    [Test]
    public async Task Recent_lists_the_last_three_opened_newest_first_each_once_with_its_age()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        foreach (var item in new ItemRef[]
        {
            new("workitem", "4150"), new("pipelinerun", "9132"), new("pullrequest", "4760"), new(HelpFeature.ItemKind, HelpTopics.TeamProfileId),
            new("workitem", "4150"),
        })
        {
            await shell.OpenBeside(item)!.Loaded;
            test.Time.Advance(TimeSpan.FromMinutes(10));
        }

        shell.SidePane.CloseAll(keep: _ => false);
        shell.OpenPalette();

        var recent = Recent(shell);
        await Assert.That(recent.Select(e => e.Label.Split(' ')[0])).IsEquivalentTo(["#4150", "The", "!4760"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(recent.Select(e => e.Detail!)).IsEquivalentTo(["10 min ago", "20 min ago", "30 min ago"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        // All of them while typing, without the limit.
        shell.Palette.Filter = "recent";
        await Assert.That(Recent(shell)).Count().IsEqualTo(4);
    }

    [Test]
    public async Task Recent_keeps_twenty_and_a_connection_change_keeps_only_the_app_s_own()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var recent = new PaletteRecent(test.Time);
        for (var i = 1; i <= PaletteRecent.Max + 2; i++)
        {
            recent.Opened(new FakeTab(new ItemRef("workitem", $"{i}")), isLocal: false);
        }

        await Assert.That(recent.Items).Count().IsEqualTo(PaletteRecent.Max);
        await Assert.That(recent.Items[0].Ref.Id).IsEqualTo($"{PaletteRecent.Max + 2}");

        var help = new FakeTab(new ItemRef(HelpFeature.ItemKind, "x"));
        var slow = new FakeTab(new ItemRef("workitem", "999"), loaded: false);
        recent.Opened(help, isLocal: true);
        recent.Opened(slow, isLocal: false);
        await Assert.That(recent.Items.Any(i => i.Ref.Id == "999")).IsFalse();

        recent.Clear();
        slow.Load();

        await Assert.That(recent.Items.Select(i => i.Ref)).IsEquivalentTo([help.Ref]);
    }

    [Test]
    public async Task Disconnecting_forgets_what_was_recent_and_nothing_of_it_is_written_or_logged()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        var tab = shell.OpenBeside(new ItemRef("workitem", "4150"))!;
        await tab.Loaded;
        var title = tab.Title!;
        shell.SidePane.CloseAll(keep: _ => false);
        shell.OpenPalette();
        await Assert.That(Recent(shell)).Count().IsEqualTo(1);
        shell.Palette.Close();

        var written = string.Concat(Directory.EnumerateFiles(test.DataDirectory, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".log", StringComparison.Ordinal))
            .Select(File.ReadAllText));
        await Assert.That(written).DoesNotContain(title);
        await test.Services.Connection.DisconnectAsync();
        shell.OpenPalette();

        await Assert.That(Lines(shell)).DoesNotContain("# Recent");
        await Assert.That(test.ReadLog()).DoesNotContain(title);
    }

    [Test]
    public async Task A_tab_opened_again_is_listened_to_once_and_counts_as_opened_last_and_a_closed_one_not_at_all()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var recent = new PaletteRecent(test.Time);
        var first = new FakeTab(new ItemRef("workitem", "1"));
        var second = new FakeTab(new ItemRef("workitem", "2"));
        recent.Opened(first, isLocal: false);
        recent.Opened(second, isLocal: false);
        test.Time.Advance(TimeSpan.FromMinutes(5));

        recent.Opened(first, isLocal: false);

        await Assert.That(first.Listeners).IsEqualTo(1);
        await Assert.That(recent.Items.Select(i => i.Ref)).IsEquivalentTo([first.Ref, second.Ref], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(recent.Items[0].OpenedAt).IsEqualTo(test.Time.GetUtcNow());

        recent.Closed(first);
        first.Retitle("Changed");

        await Assert.That(first.Listeners).IsEqualTo(0);
        await Assert.That(recent.Items[0].Title).IsEqualTo("#1 Sample");
    }

    [Test]
    public async Task Closing_a_tab_in_the_side_pane_stops_listening_and_keeps_the_item()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        var tab = shell.OpenBeside(new ItemRef("workitem", "4150"))!;
        await tab.Loaded;
        await Assert.That(shell.OpenBeside(new ItemRef("workitem", "4150"))).IsSameReferenceAs(tab);

        shell.SidePane.CloseAll();
        shell.OpenPalette();

        await Assert.That(Recent(shell)).Count().IsEqualTo(1);
    }

    [Test]
    public async Task An_item_the_typed_text_shows_is_not_listed_as_recent_too()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        await shell.OpenBeside(new ItemRef("workitem", "4150"))!.Loaded;
        shell.SidePane.CloseAll();
        shell.OpenPalette();

        shell.Palette.Filter = "#4150";

        await Assert.That(shell.Palette.Results.Any(r => r.Ref == new ItemRef("workitem", "4150"))).IsTrue();
        await Assert.That(Recent(shell)).IsEmpty();
        await Assert.That(shell.Palette.Rows.OfType<PaletteHeading>().Select(h => h.Text)).DoesNotContain("Recent");
        shell.Palette.Filter = "4150 recent";
        await Assert.That(Recent(shell)).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments("palette-level:nothing")]
    [Arguments("palette-level:actions")]
    public async Task A_level_that_cannot_open_leaves_the_palette_closed(string action)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        shell.NavigateTo(MainWindowViewModel.SettingsPage);
        await shell.WhenIdleAsync();

        await Assert.That(shell.StartAction(action)).IsFalse();

        await Assert.That(shell.Palette.IsOpen).IsFalse();
    }

    [Test]
    public async Task Every_row_of_every_page_has_an_icon_that_exists()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test);
        var icons = IconKeys();
        var missing = new List<string>();
        foreach (var page in shell.RailTop.Concat(shell.RailBottom).Select(r => r.Key).ToList())
        {
            shell.NavigateTo(page);
            await shell.WhenIdleAsync();
            shell.OpenPalette();
            foreach (var level in new[] { "as opened", "all" })
            {
                if (level == "all")
                {
                    shell.Palette.OpenLevel(level);
                }

                missing.AddRange(shell.Palette.Rows.OfType<PaletteEntry>()
                    .Where(e => !icons.Contains(e.IconKey))
                    .Select(e => $"{page}: {e.Label} ({e.IconKey})"));
            }

            await Assert.That(shell.Palette.Rows.OfType<PaletteEntry>()).IsNotEmpty();
            await Assert.That(shell.BuildCommands().All(c => c.Group is not null)).IsTrue();
            shell.Palette.Close();
        }

        await Assert.That(missing).IsEmpty();
    }

    private sealed class FakeTab(ItemRef item, bool loaded = true) : IItemTab
    {
        private string _title = "Sample";

        public event PropertyChangedEventHandler? PropertyChanged;

        public int Listeners => PropertyChanged?.GetInvocationList().Length ?? 0;

        public ItemRef Ref => item;

        public string Name => $"Item {item.Id}";

        public string ShortLabel => item.Id;

        public string? Title => _title;

        public string IconKey => "Icon.WorkItem";

        public HexColour? IconColour => null;

        public StatusKind Status => StatusKind.Neutral;

        public bool IsLoading => LoadedAt is null;

        public string? ErrorText => null;

        public DateTimeOffset? LoadedAt { get; private set; } = loaded ? DateTimeOffset.UnixEpoch : null;

        public object Content => this;

        public IPaneLinks? Links => null;

        public bool StartAction(string name) => false;

        public Task Loaded => Task.CompletedTask;

        public Task WhenIdleAsync() => Task.CompletedTask;

        public void Load()
        {
            LoadedAt = DateTimeOffset.UnixEpoch;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LoadedAt)));
        }

        public void Retitle(string title)
        {
            _title = title;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }

        public void OnShown()
        {
        }

        public void Refresh()
        {
        }

        public void Dispose()
        {
        }
    }

    private static HashSet<string> IconKeys()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "DevOpsDeck.slnx")))
        {
            directory = directory.Parent!;
        }

        var file = Path.Combine(directory.FullName, "src", "DevOpsDeck.App", "Shared", "Design", "Icons.axaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return [.. XDocument.Load(file).Descendants().Attributes(x + "Key").Select(a => a.Value)];
    }

    private static async Task<MainWindowViewModel> Shell(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start(PullRequestsFeature.PageKey);
        await shell.WhenIdleAsync();
        return shell;
    }

    private static async Task Select4821(MainWindowViewModel shell)
    {
        await Assert.That(shell.StartAction("select-pull-request:4821")).IsTrue();
        await shell.WhenIdleAsync();
    }

    private static string Title(MainWindowViewModel shell) => ((IPanePage)shell.CurrentPage!).Subject!.Title!;

    private static List<PaletteEntry> Recent(MainWindowViewModel shell) =>
        [.. shell.Palette.Rows.OfType<PaletteEntry>().Where(e => e.Command.Group?.Kind == PaletteGroupKind.Recent && e.Command.Opens is null)];

    private static List<string> Lines(MainWindowViewModel shell) =>
        [.. shell.Palette.Rows.Select(r => r is PaletteHeading heading ? "# " + heading.Text : ((PaletteEntry)r).Label)];
}
