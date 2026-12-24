using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Items;

/// <summary>What the tests of a side tab's poll wait on: a loop's next wait, or its end, never for ever.</summary>
public class ParkSignalTests
{
    [Test]
    public async Task A_loop_that_ends_without_waiting_again_ends_the_wait_for_it()
    {
        var signal = new ParkSignal();
        var first = new TaskCompletionSource();
        var loop = signal.RunAsync(() => signal.WaitAsync(first.Task));
        var parked = await signal.ParkedAsync(0);
        var next = signal.ParkedAsync(parked);
        await Assert.That(next.IsCompleted).IsFalse();

        first.SetResult();
        await loop;

        await Assert.That(await next).IsEqualTo(0);
        await Assert.That(await signal.ParkedAsync(parked)).IsEqualTo(0);
    }

    [Test]
    public async Task A_loop_that_never_starts_fails_the_test_that_waits_for_it_and_says_so()
    {
        var signal = new ParkSignal();

        var failure = await Assert.ThrowsAsync<TimeoutException>(() => Wait.ForAsync(signal.ParkedAsync(0), limit: TimeSpan.FromMilliseconds(20)));

        await Assert.That(failure!.Message).IsEqualTo("Waited 0 s for: signal.ParkedAsync(0)");
    }

    [Test]
    public async Task A_stopped_loop_never_hides_the_wait_of_the_one_in_its_place()
    {
        var signal = new ParkSignal();
        var (first, second) = (new TaskCompletionSource(), new TaskCompletionSource());
        var stopped = signal.RunAsync(() => signal.WaitAsync(first.Task));
        var started = signal.RunAsync(() => signal.WaitAsync(second.Task));
        first.SetResult();
        await stopped;

        var parked = signal.ParkedAsync(0);
        await Assert.That(parked.IsCompleted).IsTrue();
        await Assert.That(await parked).IsEqualTo(2);
        second.SetResult();
        await started;
    }
}
