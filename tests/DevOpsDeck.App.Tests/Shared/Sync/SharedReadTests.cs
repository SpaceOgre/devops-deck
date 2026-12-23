using DevOpsDeck.App.Shared.Sync;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Sync;

/// <summary>One answer for everyone who needs it: one read at a time, its age on a clock the test sets, and no failure kept.</summary>
public class SharedReadTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly List<TaskCompletionSource<string>> _reads = [];

    [Test]
    public async Task Everyone_who_asks_meanwhile_gets_the_one_read_and_later_its_answer()
    {
        var shared = Create();
        var first = shared.GetAsync(CancellationToken.None);
        var second = shared.GetAsync(CancellationToken.None);
        await Assert.That(_reads.Count).IsEqualTo(1);

        _reads[0].SetResult("one");

        await Assert.That(await first).IsEqualTo("one");
        await Assert.That(await second).IsEqualTo("one");
        _time.Advance(TimeSpan.FromDays(30));
        await Assert.That(await shared.GetAsync(CancellationToken.None)).IsEqualTo("one");
        await Assert.That(_reads.Count).IsEqualTo(1);
    }

    [Test]
    public async Task An_answer_is_as_old_as_the_start_of_its_read()
    {
        var shared = Create(TimeSpan.FromMinutes(10));
        var first = shared.GetAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(9));
        _reads[0].SetResult("one");
        await first;
        await Assert.That(await shared.GetAsync(CancellationToken.None)).IsEqualTo("one");

        _time.Advance(TimeSpan.FromMinutes(1));
        var later = shared.GetAsync(CancellationToken.None);
        await Assert.That(_reads.Count).IsEqualTo(2);
        _reads[1].SetResult("two");
        await Assert.That(await later).IsEqualTo("two");
    }

    [Test]
    public async Task A_failure_reaches_everyone_who_waited_and_the_next_one_reads_again()
    {
        var shared = Create();
        var first = shared.GetAsync(CancellationToken.None);
        var second = shared.GetAsync(CancellationToken.None);
        _reads[0].SetException(new InvalidOperationException("refused"));

        await Assert.That(async () => await first).Throws<InvalidOperationException>();
        await Assert.That(async () => await second).Throws<InvalidOperationException>();
        var next = shared.GetAsync(CancellationToken.None);
        _reads[1].SetResult("two");
        await Assert.That(await next).IsEqualTo("two");
    }

    [Test]
    public async Task After_outdate_nobody_new_gets_a_read_that_started_before_it()
    {
        var shared = Create();
        var before = shared.GetAsync(CancellationToken.None);
        shared.Outdate();
        var after = shared.GetAsync(CancellationToken.None);
        await Assert.That(_reads.Count).IsEqualTo(2);

        // The older read ends last: it goes to the one who waited for it, and does not replace the newer answer.
        _reads[1].SetResult("new");
        await Assert.That(await after).IsEqualTo("new");
        _reads[0].SetResult("old");
        await Assert.That(await before).IsEqualTo("old");
        await Assert.That(await shared.GetAsync(CancellationToken.None)).IsEqualTo("new");
    }

    [Test]
    public async Task One_who_stops_waiting_does_not_stop_the_read()
    {
        var shared = Create();
        using var stop = new CancellationTokenSource();
        var gone = shared.GetAsync(stop.Token);
        var stays = shared.GetAsync(CancellationToken.None);
        await stop.CancelAsync();

        await Assert.That(async () => await gone).Throws<OperationCanceledException>();
        _reads[0].SetResult("one");
        await Assert.That(await stays).IsEqualTo("one");
    }

    private SharedRead<string> Create(TimeSpan? maxAge = null) => new(
        () =>
        {
            _reads.Add(new TaskCompletionSource<string>());
            return _reads[^1].Task;
        },
        _time,
        maxAge);
}
