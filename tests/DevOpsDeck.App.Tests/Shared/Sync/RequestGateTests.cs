using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Tests.Shared.Sync;

public class RequestGateTests
{
    [Test]
    public async Task Runs_at_most_its_limit_at_once_and_starts_the_next_when_one_ends()
    {
        using var gate = new RequestGate(2);
        var calls = Enumerable.Range(0, 3).Select(_ => new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var started = new List<int>();

        var runs = calls.Select((call, i) => gate.RunAsync(
            _ =>
            {
                lock (started)
                {
                    started.Add(i);
                }

                return call.Task;
            },
            CancellationToken.None)).ToArray();

        await Assert.That(started).IsEquivalentTo([0, 1]);

        calls[0].SetResult(10);
        await Assert.That(await runs[0]).IsEqualTo(10);
        calls[2].SetResult(12);
        await Assert.That(await runs[2]).IsEqualTo(12);
        await Assert.That(started).Contains(2);

        calls[1].SetResult(11);
        await Assert.That(await runs[1]).IsEqualTo(11);
    }

    [Test]
    public async Task A_failed_call_frees_its_place()
    {
        using var gate = new RequestGate(1);

        await Assert.That(() => gate.RunAsync<int>(_ => throw new InvalidOperationException("boom"), CancellationToken.None))
            .Throws<InvalidOperationException>();

        await Assert.That(await gate.RunAsync(_ => Task.FromResult(1), CancellationToken.None)).IsEqualTo(1);
    }
}
