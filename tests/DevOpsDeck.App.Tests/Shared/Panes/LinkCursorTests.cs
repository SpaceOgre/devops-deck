using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Shared.Panes;

public class LinkCursorTests
{
    private static LinkCursor Cursor(List<object> opened) => new(v =>
    {
        opened.Add(v);
        return Task.CompletedTask;
    });

    [Test]
    public async Task Moves_from_none_to_the_first_or_last_and_stops_at_the_ends()
    {
        var cursor = Cursor([]);
        await Assert.That(cursor.Move(1)).IsFalse();

        cursor.Reset([1, 2, 3]);
        cursor.Move(-1);
        await Assert.That(cursor.Current!.Value).IsEqualTo(3);
        cursor.Move(5);
        await Assert.That(cursor.Current!.Value).IsEqualTo(3);
        cursor.Move(-5);
        await Assert.That(cursor.Current!.Value).IsEqualTo(1);
        await Assert.That(cursor.Items.Count(i => i.IsCursor)).IsEqualTo(1);

        cursor.Reset([2, 3]);
        await Assert.That(cursor.Current).IsNull();
        cursor.Move(1);
        await Assert.That(cursor.Current!.Value).IsEqualTo(2);
    }

    [Test]
    public async Task A_reload_keeps_the_cursor_on_the_same_link_and_a_click_moves_it_there()
    {
        var opened = new List<object>();
        var cursor = Cursor(opened);
        cursor.Reset(["a", "b"]);
        cursor.Move(1);
        cursor.Move(1);

        cursor.Reset(["x", "b"], keep: true);
        await Assert.That(cursor.Current!.Value).IsEqualTo("b");
        await Assert.That(cursor.Items[1].IsCursor).IsTrue();
        cursor.Reset(["x"], keep: true);
        await Assert.That(cursor.Current).IsNull();

        await cursor.OpenAsync(cursor.Items[0]);
        await Assert.That(cursor.Current!.Value).IsEqualTo("x");
        await Assert.That(cursor.OpenCurrent()).IsTrue();
        await Assert.That(opened.Cast<string>()).IsEquivalentTo(["x", "x"]);
    }
}
