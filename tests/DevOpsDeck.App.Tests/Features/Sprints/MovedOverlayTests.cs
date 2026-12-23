using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// A moved item's overlay: it carries the answered revision, a read already under way when the move was answered does
/// not drop it (that read may hold the old place), and the first read started after the move does.
/// </summary>
public class MovedOverlayTests
{
    private static readonly WorkItemSnapshot _story =
        new(4165, 2, "User Story", "Credit limit", "New", null, null, "Sample Project", null, null, string.Empty, false);

    [Test]
    public async Task Only_a_read_started_after_the_move_drops_it()
    {
        var marks = new ReadMarks();
        var overlay = new MovedOverlay();
        var slow = new TaskCompletionSource<string>();
        var load = marks.Wrap(_ => slow.Task);

        // A read starts (a poll), then the move is answered while it is under way.
        var under = load(CancellationToken.None);
        overlay.Add([new MovedItem(4165, @"Sample Project\Sprint 25", 10)], marks);
        await Assert.That(overlay.Apply(_story).IterationPath).IsEqualTo(@"Sample Project\Sprint 25");
        await Assert.That(overlay.Apply(_story).Rev).IsEqualTo(10);

        // That read lands with the old place: the overlay stays.
        slow.SetResult("old");
        await under;
        marks.OnApplied();
        overlay.OnApplied(marks);
        await Assert.That(overlay.IsEmpty).IsFalse();
        await Assert.That(overlay.Apply(_story).Rev).IsEqualTo(10);

        // The next read started after the move: it is the truth now.
        await marks.Wrap(_ => Task.FromResult("new"))(CancellationToken.None);
        marks.OnApplied();
        overlay.OnApplied(marks);
        await Assert.That(overlay.IsEmpty).IsTrue();
        await Assert.That(overlay.Apply(_story)).IsEqualTo(_story);
    }

    [Test]
    public async Task A_new_lists_first_read_drops_it_and_a_list_kept_running_goes_on_with_its_numbers()
    {
        var old = new ReadMarks();
        for (var i = 0; i < 5; i++)
        {
            await old.Wrap(_ => Task.FromResult("read"))(CancellationToken.None);
        }

        var under = new TaskCompletionSource<string>();
        var load = old.Wrap(_ => under.Task)(CancellationToken.None);
        var overlay = new MovedOverlay();
        overlay.Add([new MovedItem(4165, @"Sample Project\Sprint 25", 10)], old);

        // Leased again while something else kept it running: the read under way is still from before the move.
        overlay.Restart(old);
        under.SetResult("old");
        await load;
        old.OnApplied();
        overlay.OnApplied(old);
        await Assert.That(overlay.IsEmpty).IsFalse();

        var fresh = new ReadMarks();
        overlay.Restart(fresh);
        await fresh.Wrap(_ => Task.FromResult("new"))(CancellationToken.None);
        fresh.OnApplied();
        overlay.OnApplied(fresh);
        await Assert.That(overlay.IsEmpty).IsTrue();
    }

    [Test]
    public async Task A_cached_value_applied_before_any_read_does_not_drop_it()
    {
        var marks = new ReadMarks();
        var overlay = new MovedOverlay();
        overlay.Add([new MovedItem(4165, @"Sample Project\Sprint 25", 10)], marks);
        marks.OnApplied();
        overlay.OnApplied(marks);
        await Assert.That(overlay.IsEmpty).IsFalse();
    }
}
