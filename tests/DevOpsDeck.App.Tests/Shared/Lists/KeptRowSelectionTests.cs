using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Lists;

/// <summary>The one rule for a selected row that left its list (<see cref="RowSelection{TRow}.Kept"/>), without a slice.</summary>
public class KeptRowSelectionTests
{
    [Test]
    public async Task A_picked_row_that_left_stays_in_its_place_uncounted_until_another_is_selected()
    {
        using var page = new Page("a", "b", "c", "d");
        page.Selection.SelectRow(page.Row("c"));

        // Its neighbours change too: a new first row, and the one above it went.
        page.Refresh("new", "a", "d");

        await Assert.That(page.Names).IsEqualTo("new a c d");
        await Assert.That(page.Group.Listed).IsEqualTo(3);
        await Assert.That(page.Selection.Selected!.Name).IsEqualTo("c");
        await Assert.That(page.Selection.Kept).IsSameReferenceAs(page.Selection.Selected);
        await Assert.That(page.Selection.Selected.KeptReason).IsEqualTo("No longer waits for you");

        var left = 0;
        page.Selection.KeptLeft += (_, _) => left++;
        await Assert.That(page.Selection.Move(1)!.Name).IsEqualTo("d");
        await Assert.That(page.Names).IsEqualTo("new a d");
        await Assert.That(page.Selection.Kept).IsNull();
        await Assert.That(left).IsEqualTo(1);
    }

    [Test]
    public async Task There_are_never_two_kept_rows()
    {
        using var page = new Page("a", "b", "c");
        page.Selection.SelectRow(page.Row("a"));
        page.Refresh("b", "c");
        page.Selection.SelectRow(page.Row("b"));
        page.Refresh("c");

        await Assert.That(page.Names).IsEqualTo("b c");
        await Assert.That(page.Group.Count(r => r.IsKept)).IsEqualTo(1);
    }

    [Test]
    public async Task A_row_chosen_by_itself_gives_way_and_one_acted_on_does_not()
    {
        using var page = new Page("a", "b");
        await Assert.That(page.Selection.Selected!.Name).IsEqualTo("a");
        await Assert.That(page.Selection.IsPicked).IsFalse();
        page.Refresh("b");
        await Assert.That(page.Names).IsEqualTo("b");
        await Assert.That(page.Selection.Selected!.Name).IsEqualTo("b");

        page.Selection.Claim();
        await Assert.That(page.Selection.IsPicked).IsTrue();
        page.Refresh();
        await Assert.That(page.Names).IsEqualTo("b");
        await Assert.That(page.Group.Listed).IsEqualTo(0);
    }

    [Test]
    public async Task A_filter_the_user_changed_replaces_the_selection_also_a_kept_one()
    {
        using var page = new Page("a", "b", "c");
        page.Selection.SelectRow(page.Row("b"));
        page.Refresh(refreshed: false, "a", "c");
        await Assert.That(page.Names).IsEqualTo("a c");
        await Assert.That(page.Selection.Selected!.Name).IsEqualTo("a");

        page.Selection.SelectRow(page.Row("c"));
        page.Refresh("a");
        await Assert.That(page.Names).IsEqualTo("a c");
        page.Refresh(refreshed: false, "a");
        await Assert.That(page.Names).IsEqualTo("a");
    }

    [Test]
    public async Task A_kept_row_that_comes_back_is_there_once_where_its_list_has_it()
    {
        using var page = new Page("a", "b", "c");
        var row = page.Row("a");
        page.Selection.SelectRow(row);
        page.Refresh("b", "c");
        page.Refresh("b", "c", "a");

        await Assert.That(page.Names).IsEqualTo("b c a");
        await Assert.That(page.Selection.Selected).IsSameReferenceAs(row);
        await Assert.That(row.IsKept).IsFalse();
        await Assert.That(page.Group.Listed).IsEqualTo(3);
    }

    [Test]
    public async Task It_is_read_once_for_each_read_of_its_list_and_never_when_nothing_is_kept()
    {
        using var page = new Page("a", "b");
        var reads = 0;
        page.ReadKeptWith(() =>
        {
            reads++;
            return () => reads == 1 ? "Changed" : null;
        });
        page.Selection.SelectRow(page.Row("a"));
        page.Refresh("a", "b");
        await Assert.That(reads).IsEqualTo(0);

        page.Refresh("b");
        await page.Selection.KeptRead.Loaded;
        await Assert.That(reads).IsEqualTo(1);
        await Assert.That(page.Row("a").KeptReason).IsEqualTo("Changed");

        // The same read shown again (another source of the page answered) reads nothing.
        page.ShowAgain("b");
        await Assert.That(reads).IsEqualTo(1);

        page.Refresh("b");
        await page.Selection.KeptRead.Loaded;
        await Assert.That(reads).IsEqualTo(2);
        await Assert.That(page.Row("a").KeptReason).IsEqualTo("No longer waits for you");

        page.Selection.SelectRow(page.Row("b"));
        page.Refresh("b");
        await Assert.That(reads).IsEqualTo(2);
    }

    [Test]
    public async Task What_is_final_is_read_no_more_until_the_user_acts_on_it()
    {
        using var page = new Page("a", "b");
        var reads = 0;
        page.ReadKeptWith(() =>
        {
            reads++;
            return () => "Completed";
        }, isFinal: _ => true);
        page.Selection.SelectRow(page.Row("a"));

        // Final from the start (a failed run that a newer one replaced): still read once, for the reason.
        for (var i = 0; i < 3; i++)
        {
            page.Refresh("b");
            await page.Selection.KeptRead.Loaded;
        }

        await Assert.That(reads).IsEqualTo(1);
        await Assert.That(page.Row("a").KeptReason).IsEqualTo("Completed");

        page.Selection.Claim();
        page.Refresh("b");
        await page.Selection.KeptRead.Loaded;
        await Assert.That(reads).IsEqualTo(2);
    }

    [Test]
    public async Task A_failed_read_keeps_the_row_and_its_reason_and_the_next_refresh_reads_again()
    {
        using var page = new Page("a", "b");
        var reads = 0;
        page.ReadKeptWith(() => ++reads == 1 ? throw new AdoApiException(AdoErrorKind.Unexpected, "No answer.") : () => "Completed", isFinal: _ => true);
        page.Selection.SelectRow(page.Row("a"));

        page.Refresh("b");
        await page.Selection.KeptRead.Loaded;
        await Assert.That(page.Names).IsEqualTo("a b");
        await Assert.That(page.Selection.Selected).IsSameReferenceAs(page.Row("a"));
        await Assert.That(page.Row("a").KeptReason).IsEqualTo("No longer waits for you");

        page.Refresh("b");
        await page.Selection.KeptRead.Loaded;
        await Assert.That(reads).IsEqualTo(2);
        await Assert.That(page.Row("a").KeptReason).IsEqualTo("Completed");
    }

    [Test]
    public async Task Nothing_is_read_while_the_window_is_hidden_and_once_it_is_back_the_next_refresh_reads()
    {
        using var page = new Page("a", "b");
        var reads = 0;
        page.ReadKeptWith(() =>
        {
            reads++;
            return () => null;
        });
        page.Selection.SelectRow(page.Row("a"));
        page.Visibility.IsWindowVisible = false;
        page.Refresh("b");
        page.Refresh("b");
        await page.Selection.KeptRead.Loaded;
        await Assert.That(reads).IsEqualTo(0);
        await Assert.That(page.Names).IsEqualTo("a b");

        page.Visibility.IsWindowVisible = true;
        page.ShowAgain("b");
        await page.Selection.KeptRead.Loaded;
        await Assert.That(reads).IsEqualTo(1);
    }

    [Test]
    public async Task Another_page_with_the_same_row_counts_it_as_its_own_before_and_after_it_is_let_go()
    {
        using var page = new Page("a", "b");
        using var other = new Page("b");
        page.Selection.SelectRow(page.Row("a"));
        page.Refresh("b");
        RowGroup<Row> elsewhere = [];
        other.Selection.Fill(elsewhere, [page.Row("a"), page.Row("b")]);

        await Assert.That(page.Group.Listed).IsEqualTo(1);
        await Assert.That(elsewhere.Listed).IsEqualTo(2);
        page.Selection.IsShown = false;
        await Assert.That(elsewhere.Listed).IsEqualTo(2);
        await Assert.That(page.Row("a").IsKept).IsFalse();
    }

    [Test]
    public async Task Leaving_the_page_lets_it_go_and_nothing_is_kept_while_it_is_hidden()
    {
        using var page = new Page("a", "b", "c");
        page.Selection.SelectRow(page.Row("b"));
        page.Refresh("a", "c");
        page.Selection.IsShown = false;
        await Assert.That(page.Names).IsEqualTo("a c");
        page.Selection.IsShown = true;
        await Assert.That(page.Selection.Selected!.Name).IsEqualTo("a");

        page.Selection.SelectRow(page.Row("c"));
        page.Selection.IsShown = false;
        page.Refresh("a");
        await Assert.That(page.Names).IsEqualTo("a");
    }

    private sealed class Page : IDisposable
    {
        private readonly Dictionary<string, Row> _rows = [];
        private object _read = new();

        public Page(params string[] names)
        {
            Selection = new RowSelection<Row>(() => Group, row => row.Name);
            Refresh(names);
        }

        public RowGroup<Row> Group { get; } = [];

        public RowSelection<Row> Selection { get; }

        public AppVisibility Visibility { get; } = new();

        public string Names => string.Join(' ', Group.Select(r => r.Name));

        public Row Row(string name) => _rows.TryGetValue(name, out var row) ? row : _rows[name] = new Row(name);

        public void Refresh(params string[] names) => Refresh(refreshed: true, names);

        public void Refresh(bool refreshed, params string[] names)
        {
            _read = new object();
            Show(refreshed, names);
        }

        public void ShowAgain(params string[] names) => Show(refreshed: true, names);

        public void ReadKeptWith(Func<Func<string?>> read, Func<Row, bool>? isFinal = null) =>
            Selection.ReadKeptWith(Visibility, () => _read, async (_, _) => await Task.FromResult(read()), isFinal);

        public void Dispose() => Selection.Dispose();

        private void Show(bool refreshed, string[] names)
        {
            Selection.Arrange(names, refreshed);
            Selection.Fill(Group, [.. names.Select(Row)]);
            Selection.Keep();
        }
    }

    private sealed class Row(string name) : FetchedRow
    {
        public string Name { get; } = name;
    }
}
