using DevOpsDeck.AzureDevOps;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests;

public sealed class TroubleTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero));

    [Test]
    public async Task When_reads_as_a_person_says_it()
    {
        await Assert.That(Trouble.Clock(_time.GetUtcNow().AddHours(-1), _time)).IsEqualTo("08:30");
        await Assert.That(Trouble.Clock(_time.GetUtcNow().AddHours(-17), _time)).IsEqualTo("yesterday 16:30");
        await Assert.That(Trouble.Clock(_time.GetUtcNow().AddDays(-3), _time)).IsEqualTo("11 Dec 09:30");
    }

    [Test]
    public async Task A_failure_the_app_does_not_know_shows_nothing_of_it()
    {
        var trouble = Trouble.Of(new InvalidOperationException("secret words"), ReadSubject.PullRequests, _time);
        await Assert.That(trouble.Kind).IsEqualTo(TroubleKind.Other);
        await Assert.That(trouble.Text).DoesNotContain("secret");
    }

    [Test]
    public async Task An_item_of_another_project_says_so()
    {
        var trouble = Trouble.Of(new AdoApiException(AdoErrorKind.OtherProject, "Run 7 is in Platform."), ReadSubject.PullRequest, _time);
        await Assert.That(trouble).IsEqualTo(new Trouble(TroubleKind.CannotBeRead, "It is in another project."));
        await Assert.That(trouble.StopsReading(_time)).IsFalse();
    }

    [Test]
    public async Task Slow_is_said_after_ten_seconds_and_taken_back_with_the_answer()
    {
        var load = new Load<string>(ReadSubject.PullRequests, _time);
        var answer = new TaskCompletionSource<string>();
        var reading = load.RunAsync(_ => answer.Task);
        _time.Advance(Load<string>.SlowAfter - TimeSpan.FromSeconds(1));
        await Assert.That(load.IsSlow).IsFalse();
        _time.Advance(TimeSpan.FromSeconds(1));
        await Assert.That(load.IsSlow).IsTrue();
        await Assert.That(load.IsReading).IsTrue();

        answer.SetResult("here");
        await reading;
        await Assert.That(load.IsSlow).IsFalse();
        await Assert.That(load.IsReading).IsFalse();
        await Assert.That(load.Value).IsEqualTo("here");
    }

    [Test]
    public async Task A_failure_keeps_what_was_read_and_the_next_answer_clears_it()
    {
        var load = new Load<string>(ReadSubject.PullRequests, _time);
        await load.RunAsync(_ => Task.FromResult("first"));
        await load.RunAsync(_ => throw new InvalidOperationException());
        await Assert.That(load.Value).IsEqualTo("first");
        await Assert.That(load.Trouble).IsNotNull();
        await load.RunAsync(_ => Task.FromResult("second"));
        await Assert.That(load.Trouble).IsNull();
        await Assert.That(load.Value).IsEqualTo("second");
    }

    [Test]
    public async Task An_older_read_that_ends_late_changes_nothing()
    {
        var load = new Load<string>(ReadSubject.PullRequests, _time);
        var late = new TaskCompletionSource<string>();
        var first = load.RunAsync(_ => late.Task);
        await load.RunAsync(_ => Task.FromResult("second"));
        late.SetResult("first");
        await first;
        await Assert.That(load.Value).IsEqualTo("second");
        await Assert.That(load.IsReading).IsFalse();
    }
}
