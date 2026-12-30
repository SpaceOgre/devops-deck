using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.PullRequests;

/// <summary>The bar over a file: what stands where, its words, the next change and the whole file.</summary>
public sealed class CodeBarTests
{
    private static readonly CodeTool[] _changedFile = [CodeTool.Files, CodeTool.NextChange, CodeTool.WholeFile, CodeTool.Wrap, CodeTool.Find];

    [Test]
    [Arguments(915, 1, 50, true, "")]
    [Arguments(560, 1, 50, true, "Wrap")]
    [Arguments(560, 2, 70, true, "Wrap,NextChange,WholeFile")]
    [Arguments(559, 1, 50, false, "")]
    [Arguments(412, 1, 50, false, "")]
    [Arguments(360, 1, 50, false, "")]
    [Arguments(320, 1, 50, false, "Wrap")]
    [Arguments(320, 2, 70, false, "Wrap")]
    [Arguments(320, 2, 110, false, "Wrap,NextChange")]
    public async Task What_has_no_room_goes_under_the_dots_wrap_first(double width, double factor, double label, bool isOneRow, string under)
    {
        var plan = CodeBarRules.Of(width, factor, label, _changedFile);
        await Assert.That(plan.IsOneRow).IsEqualTo(isOneRow);
        await Assert.That(string.Join(',', plan.UnderDots)).IsEqualTo(under);
        await Assert.That(plan.InRow.Concat(plan.UnderDots)).IsEquivalentTo(_changedFile);

        // What stays fits, with back, the name and the dots beside it in one row.
        var room = isOneRow ? width - 96 - (160 * Math.Min(factor, 1.3)) : width;
        await Assert.That(CodeBarRules.Width(plan.InRow, label)).IsLessThanOrEqualTo(room);
    }

    [Test]
    public async Task A_repository_file_upright_has_its_two_tools_below_the_name()
    {
        var plan = CodeBarRules.Of(412, 1, 0, [CodeTool.Wrap, CodeTool.Find]);
        await Assert.That(plan.IsOneRow).IsFalse();
        await Assert.That(plan.UnderDots).IsEmpty();
    }

    [Test]
    public async Task The_words_name_the_file_the_pull_request_and_the_switches()
    {
        await Assert.That(CodeBarWords.Path("/src/Orders.Api/Invoices/Create.cs")).IsEqualTo(("Create.cs", "src/Orders.Api/Invoices", "src/Orders.Api/Invoices/Create.cs"));
        await Assert.That(CodeBarWords.Path("/readme.md")).IsEqualTo(("readme.md", null, "readme.md"));
        await Assert.That(CodeBarWords.Files(0, 45)).IsEqualTo("1 of 45");
        await Assert.That(CodeBarWords.Files(-1, 0)).IsEqualTo("Files");
        await Assert.That(CodeBarWords.AllFiles(0, 45)).IsEqualTo("File 1 of 45, all files");
        await Assert.That(CodeBarWords.BackTo(4821)).IsEqualTo("Back, !4821");
        await Assert.That(CodeBarWords.Switch("Whole file", true)).IsEqualTo("Whole file, on");
    }

    [Test]
    public async Task A_block_of_changed_lines_is_one_also_with_a_comment_in_it_and_a_gap_ends_it()
    {
        IReadOnlyList<FileRow> rows = [Line(1), Line(2, LineChange.Removed), Comment(), new NoteRow("A note"), Line(2, LineChange.Added), Line(3), Line(4, LineChange.Added), new GapRow(9, 4), Line(14, LineChange.Added)];
        await Assert.That(ChangedBlocks.In(rows)).IsEquivalentTo([1, 6, 8]);
        await Assert.That(ChangedBlocks.In([Line(1, LineChange.Added), Line(2, LineChange.Added)])).IsEquivalentTo([0]);
        await Assert.That(ChangedBlocks.In([Line(1), new GapRow(5, 1), Comment()])).IsEmpty();
    }

    [Test]
    public async Task Next_change_is_the_first_below_the_top_and_after_the_last_the_first_again()
    {
        double[] tops = [100, 400, 900];
        await Assert.That(ChangedBlocks.Next(tops, 0, null)).IsEqualTo((0, false));
        await Assert.That(ChangedBlocks.Next(tops, 100, null)).IsEqualTo((1, false));
        await Assert.That(ChangedBlocks.Next(tops, 500, null)).IsEqualTo((2, false));
        await Assert.That(ChangedBlocks.Next(tops, 900, null)).IsEqualTo((0, true));

        // Not moved since it went there: the one after, also at the end of a file that cannot be scrolled further.
        await Assert.That(ChangedBlocks.Next(tops, 340, 1)).IsEqualTo((2, false));
        await Assert.That(ChangedBlocks.Next(tops, 340, 2)).IsEqualTo((0, true));
    }

    [Test]
    public async Task The_line_at_the_top_keeps_its_place_or_the_nearest_one_that_is_shown()
    {
        IReadOnlyList<FileRow> whole = [Line(1), Line(2), Line(3), Line(4), Line(5, LineChange.Added)];
        IReadOnlyList<FileRow> gaps = [new GapRow(3, 0), Line(4), Line(5, LineChange.Added)];
        await Assert.That(ChangedBlocks.Kept(gaps, 1, whole)).IsEqualTo((3, 1));
        await Assert.That(ChangedBlocks.Kept(whole, 1, gaps)).IsEqualTo((1, 3));
        await Assert.That(ChangedBlocks.Kept(gaps, 0, whole)).IsEqualTo((3, 1));
        await Assert.That(ChangedBlocks.Kept([Line(9)], 0, gaps)).IsNull();
    }

    [Test]
    public async Task The_whole_file_opens_every_gap_without_a_request_and_off_keeps_what_was_opened_by_hand()
    {
        using var phone = new InventedPhone();
        var (file, gap) = await WithGapsAsync(phone);
        var rows = file.Rows.Count;
        file.OpenGap(gap.Key);
        var opened = file.Rows.Count;
        var requests = phone.Requests.Count;

        file.ShowWhole(true);
        await Assert.That(file.Rows.OfType<GapRow>()).IsEmpty();
        file.ShowWhole(false);
        await Assert.That(file.Rows.Count).IsEqualTo(opened);
        await Assert.That(opened).IsGreaterThan(rows);
        await Assert.That(phone.Requests.Count).IsEqualTo(requests);
    }

    [Test]
    public async Task The_whole_file_turned_off_closes_what_finding_had_opened()
    {
        using var phone = new InventedPhone();
        var (file, _) = await WithGapsAsync(phone);
        var rows = file.Rows.Count;
        file.ShowWhole(true);
        file.Find.Open();
        file.Find.Close();
        file.ShowWhole(false);
        await Assert.That(file.Rows.Count).IsEqualTo(rows);
    }

    [Test]
    public async Task The_whole_file_is_one_choice_that_is_kept_and_an_old_settings_file_has_it_off()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await Assert.That(phone.App.Settings.WholeFile).IsFalse();
        phone.App.ShowWholeFiles(true);
        await Assert.That(phone.Again().Settings.WholeFile).IsTrue();

        var file = Path.Combine(phone.Folder, "settings.json");
        var text = await File.ReadAllTextAsync(file);
        await File.WriteAllTextAsync(file, text.Replace("\"WholeFile\":true,", string.Empty, StringComparison.Ordinal));
        await Assert.That(await File.ReadAllTextAsync(file)).DoesNotContain("WholeFile");
        await Assert.That(phone.Again().Settings.WholeFile).IsFalse();
    }

    [Test]
    public async Task What_the_dots_opened_is_not_saved()
    {
        var navigation = new Navigation();
        navigation.Push(new FileScreen(4821, "/a.cs"));
        navigation.Push(new FileMenuSheet(new FileMenu("!4821", [])));
        var other = new Navigation();
        other.Restore(navigation.Save(null), null);
        await Assert.That(other.Top).IsEqualTo(new FileScreen(4821, "/a.cs"));
    }

    private static async Task<(FilePage File, GapRow Gap)> WithGapsAsync(InventedPhone phone)
    {
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        foreach (var changed in page.Files.Value!.Shown)
        {
            var file = phone.Session.File(4821, changed.Path);
            await file.OpenAsync();
            if (file.Rows.OfType<GapRow>().FirstOrDefault() is { } gap && file.Rows.OfType<GapRow>().Count() > 1)
            {
                return (file, gap);
            }
        }

        throw new InvalidOperationException("No file of !4821 has two gaps.");
    }

    private static CodeRow Line(int number, LineChange change = LineChange.None) =>
        new(number.ToString(System.Globalization.CultureInfo.InvariantCulture), change, "text", [], []);

    private static ThreadRow Comment() => new(new PullRequestThread(1, ThreadStatus.Active, "/a.cs", 1, []), null);

    [Test]
    public async Task The_viewed_mark_keeps_its_place_in_the_narrowest_one_row()
    {
        var plan = CodeBarRules.Of(CodeBarRules.OneRowFrom, 1.3, 60, [CodeTool.Files, CodeTool.NextChange, CodeTool.WholeFile, CodeTool.Wrap, CodeTool.Find, CodeTool.Viewed]);

        await Assert.That(plan.InRow).Contains(CodeTool.Viewed);
        await Assert.That(plan.UnderDots).DoesNotContain(CodeTool.Viewed);
    }
}
