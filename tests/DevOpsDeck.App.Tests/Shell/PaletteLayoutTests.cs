using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The palette's groups as plain data: what the just-opened view holds and in what order, what typing lists, the levels
/// and Escape, and that the keys skip the headings.
/// </summary>
public class PaletteLayoutTests
{
    private static readonly PaletteGroup _subject = new(PaletteGroupKind.Subject, "Selected: !1 Sample", "Icon.PullRequest")
    {
        AllTitle = "All actions on !1…",
        Subject = "!1",
    };

    private static readonly PaletteGroup _side = new(PaletteGroupKind.Subject, "Side pane: Task 2 Other", "Icon.WorkItem")
    {
        AllTitle = "All actions on Task 2…",
        Subject = "Task 2",
    };

    private static readonly PaletteGroup _goTo = new(PaletteGroupKind.GoTo, "Go to", "Icon.Home") { AllTitle = "All pages…" };

    private static readonly PaletteGroup _app = new(PaletteGroupKind.App, "App", "Icon.Settings");

    [Test]
    public async Task Just_opened_shows_three_main_rows_a_group_in_rank_order_and_the_rows_that_open_the_rest()
    {
        var palette = Open();

        await Assert.That(Lines(palette)).IsEquivalentTo(
            [
                "# Selected: !1 Sample", "Approve", "Comment", "Auto-complete", "All actions on !1…",
                "# Side pane: Task 2 Other", "Move", "All actions on Task 2…",
                "# Go to", "Sprints", "Releases", "Pipelines", "All pages…",
                "All commands…",
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(palette.Selected!.Label).IsEqualTo("Approve");
    }

    [Test]
    public async Task A_group_with_nothing_to_show_is_left_out_and_with_nothing_hidden_there_is_no_all_row()
    {
        var palette = new PaletteViewModel();

        palette.Open(
        [
            Command("Sprints", _goTo, rank: 0),
            Command("Theme", _app),
        ]);

        await Assert.That(Lines(palette)).IsEquivalentTo(["# Go to", "Sprints", "All commands…"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        palette.Open([Command("Sprints", _goTo, rank: 0)]);
        await Assert.That(Lines(palette)).IsEquivalentTo(["# Go to", "Sprints"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Typing_lists_every_match_under_its_heading_with_the_match_emphasised_and_no_limit()
    {
        var palette = Open();

        palette.Filter = "e";

        await Assert.That(Lines(palette)).Contains("Reject");
        await Assert.That(Lines(palette)).Contains("Deployments");
        await Assert.That(Lines(palette)).Contains("# App");
        await Assert.That(Lines(palette)).DoesNotContain("All commands…");
        palette.Filter = "APPR";
        var row = palette.Rows.OfType<PaletteEntry>().Single();
        await Assert.That(row.Segments.Select(s => (s.Text, s.IsMatch))).IsEquivalentTo([("Appr", true), ("ove", false)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_full_title_stays_searchable_when_the_row_drops_the_prefix()
    {
        var palette = Open();

        palette.Filter = "pull request: approve";

        await Assert.That(palette.Rows.OfType<PaletteEntry>().Select(e => e.Label)).IsEquivalentTo(["Approve"]);
    }

    [Test]
    public async Task A_row_ending_in_dots_opens_its_group_and_escape_goes_back_then_closes()
    {
        var palette = Open();
        var opener = palette.Items.Single(c => c.Title == "All actions on !1…");

        palette.Current = palette.Rows.OfType<PaletteEntry>().Single(e => e.Command == opener);
        palette.RunSelected();

        await Assert.That(palette.IsOpen).IsTrue();
        await Assert.That(palette.Placeholder).IsEqualTo("All actions on !1");
        await Assert.That(Lines(palette)).IsEquivalentTo(
            ["# Selected: !1 Sample", "Reject", "Auto-complete", "Approve", "Comment"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        palette.Filter = "rej";
        await Assert.That(palette.Items.Select(c => c.Label!)).IsEquivalentTo(["Reject"]);

        palette.Back();

        await Assert.That(palette.IsOpen).IsTrue();
        await Assert.That(palette.Filter).IsEmpty();
        await Assert.That(palette.Placeholder).IsEqualTo(PaletteViewModel.DefaultPlaceholder);
        await Assert.That(palette.Selected!.Title).IsEqualTo("All actions on !1…");
        palette.Back();
        await Assert.That(palette.IsOpen).IsFalse();
    }

    [Test]
    public async Task All_commands_shows_every_group_in_full()
    {
        var palette = Open();

        await Assert.That(palette.OpenLevel("all")).IsTrue();

        await Assert.That(palette.Placeholder).IsEqualTo(PaletteLayout.AllCommandsName);
        await Assert.That(Lines(palette)).Contains("Theme");
        await Assert.That(Lines(palette)).Contains("Deployments");
        await Assert.That(Lines(palette)).Contains("Reject");
    }

    [Test]
    public async Task A_picker_has_no_headings_and_escape_closes_it()
    {
        var palette = new PaletteViewModel();
        var choices = new PaletteGroup(PaletteGroupKind.Choices, string.Empty, "Icon.ChevronRight");

        palette.Open([Command("One", choices), Command("Two", choices)], "Pick one");

        await Assert.That(Lines(palette)).IsEquivalentTo(["One", "Two"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        palette.Back();
        await Assert.That(palette.IsOpen).IsFalse();
    }

    [Test]
    public async Task The_keys_skip_the_headings_and_wrap()
    {
        var palette = Open();
        var rows = palette.Rows.OfType<PaletteEntry>().Count();

        var seen = new List<object?>();
        for (var i = 0; i < rows; i++)
        {
            seen.Add(palette.Current);
            palette.MoveSelection(1);
        }

        await Assert.That(seen.All(r => r is PaletteEntry)).IsTrue();
        await Assert.That(seen.Distinct().Count()).IsEqualTo(rows);
        await Assert.That(palette.Current).IsSameReferenceAs(seen[0]);
        palette.MoveSelection(-1);
        await Assert.That(palette.Current).IsSameReferenceAs(seen[^1]);
    }

    [Test]
    public async Task A_heading_is_never_the_current_row()
    {
        var palette = Open();
        var current = palette.Current;
        palette.Current = palette.Rows.OfType<PaletteHeading>().First();

        await Assert.That(palette.Current).IsSameReferenceAs(current);
    }

    [Test]
    public async Task A_detail_that_only_repeats_the_heading_is_not_shown()
    {
        var command = new PaletteCommand("Task 2: move", () => { }) { Group = _side, Detail = "side pane" };
        var palette = new PaletteViewModel();

        palette.Open([command]);
        palette.OpenLevel("all");

        var row = palette.Rows.OfType<PaletteEntry>().Single();
        await Assert.That(row.HasDetail).IsFalse();
        await Assert.That(row.AccessibleName).IsEqualTo("Side pane: Task 2 Other: Task 2: move");
    }

    [Test]
    [Arguments(0, "just now")]
    [Arguments(10, "10 min ago")]
    [Arguments(60, "1 h ago")]
    [Arguments(60 * 24 * 3, "3 d ago")]
    public async Task A_recent_row_says_its_age(int minutes, string expected) =>
        await Assert.That(PaletteRecent.Age(TimeSpan.FromMinutes(minutes))).IsEqualTo(expected);

    // Two subjects, each with more than its main rows, the pages (one not offered: the one shown) and a general command.
    private static PaletteViewModel Open()
    {
        var palette = new PaletteViewModel();
        palette.Open(
        [
            Command("Reject", _subject),
            Command("Auto-complete", _subject, rank: 3),
            Command("Approve", _subject, rank: 1, title: "Pull request: approve"),
            Command("Comment", _subject, rank: 2),
            Command("Move", _side, rank: 1),
            Command("Delete", _side),
            Command("Deployments", _goTo, rank: 4),
            Command("Pipelines", _goTo, rank: 2),
            Command("Sprints", _goTo, rank: 0),
            Command("Releases", _goTo, rank: 1),
            Command("Theme", _app),
        ]);
        return palette;
    }

    private static PaletteCommand Command(string label, PaletteGroup group, int? rank = null, string? title = null) =>
        new(title ?? label, () => { }) { Group = group, Label = label, QuickRank = rank };

    private static List<string> Lines(PaletteViewModel palette) =>
        [.. palette.Rows.Select(r => r is PaletteHeading heading ? "# " + heading.Text : ((PaletteEntry)r).Label)];
}
