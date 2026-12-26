using DevOpsDeck.Phone.Pipelines;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests.Pipelines;

/// <summary>When a tap on a row that may have just moved counts.</summary>
public sealed class MovedRowsTests
{
    [Test]
    public async Task A_tap_counts_again_a_moment_after_the_rows_moved()
    {
        var time = new FakeTimeProvider();
        var rows = new MovedRows(time);

        rows.Drawn(["a", "b"]);
        await Assert.That(rows.AreStill).IsTrue();

        rows.Drawn(["b", "hidden a"]);
        await Assert.That(rows.AreStill).IsFalse();

        time.Advance(MovedRows.Settle - TimeSpan.FromMilliseconds(1));
        await Assert.That(rows.AreStill).IsFalse();

        time.Advance(TimeSpan.FromMilliseconds(1));
        await Assert.That(rows.AreStill).IsTrue();

        // Drawn again as they were: nothing moved.
        rows.Drawn(["b", "hidden a"]);
        await Assert.That(rows.AreStill).IsTrue();
    }
}
