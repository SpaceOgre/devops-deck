using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Tests.Shared.Lists;

public partial class RowSelectionTests
{
    [Test]
    public async Task Move_starts_at_either_end_and_stops_there()
    {
        List<Row> rows = [new("a"), new("b"), new("c")];
        using var selection = new RowSelection<Row>(() => rows) { AutoSelect = false };

        await Assert.That(selection.Move(-1)).IsSameReferenceAs(rows[2]);
        selection.Clear();
        await Assert.That(selection.Move(1)).IsSameReferenceAs(rows[0]);
        await Assert.That(selection.Move(5)).IsSameReferenceAs(rows[2]);
        await Assert.That(selection.Move(-1)).IsSameReferenceAs(rows[1]);
        await Assert.That(new RowSelection<Row>(() => []).Move(1)).IsNull();
    }

    [Test]
    public async Task A_selected_row_recreated_with_the_same_key_stays_selected_as_its_new_row()
    {
        List<Row> rows = [new("a"), new("b")];
        using var selection = new RowSelection<Row>(() => rows, row => row.Name) { AutoSelect = false };
        selection.Selected = rows[1];

        // A refresh moved "b" to another group: a new row with the same key.
        rows[1] = new Row("b");
        selection.Keep();
        await Assert.That(selection.Selected).IsSameReferenceAs(rows[1]);

        // Without a key the row is gone and the selection with it.
        using var keyless = new RowSelection<Row>(() => rows) { AutoSelect = false };
        keyless.Selected = rows[1];
        rows[1] = new Row("b");
        keyless.Keep();
        await Assert.That(keyless.Selected).IsNull();
    }

    [Test]
    public async Task A_row_picked_in_a_list_is_selected_and_anything_else_is_ignored()
    {
        List<Row> rows = [new("a"), new("b")];
        using var selection = new RowSelection<Row>(() => rows) { AutoSelect = false };
        IRowSelection rowSelection = selection;

        rowSelection.SelectRow(rows[1]);
        await Assert.That(selection.Selected).IsSameReferenceAs(rows[1]);
        rowSelection.SelectRow("not a row");
        await Assert.That(selection.Selected).IsSameReferenceAs(rows[1]);

        // Picking the row chosen automatically makes it the user's: a new first row no longer takes its place.
        using var auto = new RowSelection<Row>(() => rows);
        auto.Keep();
        ((IRowSelection)auto).SelectRow(rows[0]);
        var picked = rows[0];
        rows.Insert(0, new Row("new"));
        auto.Keep();
        await Assert.That(auto.Selected).IsSameReferenceAs(picked);
    }

    [Test]
    public async Task With_auto_select_the_first_row_is_chosen_until_the_user_picks_one()
    {
        List<Row> rows = [new("b")];
        using var selection = new RowSelection<Row>(() => rows);
        selection.Keep();
        await Assert.That(selection.Selected!.Name).IsEqualTo("b");

        // Another list arrived and "a" is first now: the automatic choice follows.
        rows.Insert(0, new("a"));
        selection.Keep();
        await Assert.That(selection.Selected!.Name).IsEqualTo("a");

        // The user's pick stays, until it leaves the rows.
        selection.Selected = rows[1];
        rows.Insert(0, new("first"));
        selection.Keep();
        await Assert.That(selection.Selected!.Name).IsEqualTo("b");
        rows.RemoveAt(2);
        selection.Keep();
        await Assert.That(selection.Selected!.Name).IsEqualTo("first");
    }

    [Test]
    public async Task Without_auto_select_a_row_that_left_only_clears_the_selection()
    {
        List<Row> rows = [new("a"), new("b")];
        using var selection = new RowSelection<Row>(() => rows) { AutoSelect = false };
        selection.Keep();
        await Assert.That(selection.HasSelection).IsFalse();

        selection.Selected = rows[1];
        rows.RemoveAt(1);
        selection.Keep();

        await Assert.That(selection.Selected).IsNull();
    }

    [Test]
    public async Task A_chain_moves_across_both_lists_and_keeps_one_selection()
    {
        List<Row> first = [new("pr1"), new("pr2")];
        List<Row> second = [new("wi1")];
        using var a = new RowSelection<Row>(() => first) { AutoSelect = false };
        using var b = new RowSelection<Row>(() => second) { AutoSelect = false };
        IRowSelection[] chain = [a, b];
        a.Selected = first[1];

        await Assert.That(RowSelection.Move(chain, 1)).IsSameReferenceAs(second[0]);
        await Assert.That(a.HasSelection).IsFalse();
        await Assert.That(RowSelection.Move(chain, 1)).IsSameReferenceAs(second[0]);
        await Assert.That(RowSelection.Move(chain, -2)).IsSameReferenceAs(first[0]);
        await Assert.That(b.HasSelection).IsFalse();
    }

    [Test]
    public async Task Tells_when_the_selected_row_changed_and_not_after_it_was_left()
    {
        List<Row> rows = [new("a"), new("b")];
        using var selection = new RowSelection<Row>(() => rows) { AutoSelect = false };
        var changes = new List<string>();
        var selections = 0;
        selection.SelectedRowChanged += (_, e) => changes.Add(e.PropertyName ?? string.Empty);
        selection.SelectionChanged += (_, _) => selections++;

        selection.Selected = rows[0];
        rows[0].Name = "renamed";
        selection.Selected = rows[1];
        rows[0].Name = "ignored";

        await Assert.That(changes).IsEquivalentTo([nameof(Row.Name)]);
        await Assert.That(selections).IsEqualTo(2);
    }

    private sealed partial class Row(string name) : ObservableObject
    {
        [ObservableProperty]
        public partial string Name { get; set; } = name;
    }
}
