using System.Globalization;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>The attention box's rule: which lines, in which order and colour, and none when nothing is known.</summary>
public class PullRequestAttentionTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    private static readonly PullRequestSnapshot _pr = Snapshot.Sample();

    private static readonly PullRequestSnapshot _approved = _pr with { ReviewState = ReviewState.Approved };

    public static IEnumerable<Func<(string Case, PullRequestSnapshot Pr, StatusKind? Status, string[] Lines)>> Cases()
    {
        yield return () => ("nothing known", _pr with { DetailsLoaded = false }, null, []);
        yield return () => ("nothing asked for", _pr, null, []);
        yield return () => ("approved, not read whole", _approved with { DetailsLoaded = false }, null, []);
        yield return () => ("approved, no required check", _approved with { Checks = [Check("lint", CheckState.Failed, required: false)] }, StatusKind.Succeeded, ["Approved"]);
        yield return () => ("approved, one passed", _approved with { Checks = [Check("CI", CheckState.Succeeded)] }, StatusKind.Succeeded, ["Approved, and the required check passed"]);
        yield return () => ("approved, all passed", _approved with { Checks = [Check("CI", CheckState.Succeeded), Check("Links", CheckState.Succeeded)] }, StatusKind.Succeeded,
            ["Approved, and all 2 required checks passed"]);
        yield return () => ("reviews", _pr with { ReviewWaitingFor = "Noor Sample (required reviewer)" }, StatusKind.Waiting, ["Waiting for Noor Sample (required reviewer)"]);
        yield return () => ("reviews and a running check", _pr with { ReviewWaitingFor = "at least 1 approval", Checks = [Check("CI", CheckState.Running), Check("Links", CheckState.Waiting)] },
            StatusKind.Waiting, ["Waiting for at least 1 approval", "1 of 2 required checks running: CI · 1 waiting"]);
        yield return () => ("a waiting check", _approved with { Checks = [Check("CI", CheckState.Waiting)] }, StatusKind.Waiting, ["Required check waiting: CI"]);
        yield return () => ("failed checks", _approved with { Checks = [Check("A", CheckState.Failed), Check("B", CheckState.Failed), Check("C", CheckState.Failed), Check("D", CheckState.Succeeded)] },
            StatusKind.Failed, ["3 of 4 required checks failed: A, B and 1 more"]);
        yield return () => ("expired checks", _approved with { Checks = [Check("A", CheckState.Succeeded) with { IsExpired = true }, Check("B", CheckState.Succeeded)] },
            StatusKind.Waiting, ["1 of 2 required checks expired: A"]);
        yield return () => ("rejected", Votes(("Ivo Sample", -10, false), ("Sam Sample", -5, false)), StatusKind.Failed,
            ["Rejected by Ivo Sample · Sam Sample waits for the author, Noor Sample"]);
        yield return () => ("I wait", Votes(("Alex Example", -5, true)), StatusKind.Waiting, ["You wait for the author, Noor Sample"]);
        yield return () => ("two wait for me", Votes(("Ivo Sample", -5, false), ("Sam Sample", -5, false)) with { CreatedByMe = true }, StatusKind.Waiting,
            ["Ivo Sample and Sam Sample wait for you, the author"]);
        yield return () => ("I wait on my own", Votes(("Alex Example", -5, true)) with { CreatedByMe = true }, StatusKind.Waiting, ["You wait for the author"]);
        yield return () => ("at most three, the worst first",
            Votes(("Ivo Sample", -10, false)) with { HasConflicts = true, Checks = [Check("CI", CheckState.Failed), Check("Links", CheckState.Running)], ReviewWaitingFor = "x" },
            StatusKind.Failed, ["Merge conflicts with main", "1 of 2 required checks failed: CI", "Rejected by Ivo Sample"]);
        yield return () => ("in the queue", _approved with { AutoCompleteSetBy = "Noor Sample", MergeQueue = SampleMergeQueue.Read("Car 2: inspection under way") }, StatusKind.Running,
            ["Car 2: inspection under way", "Approved"]);
        yield return () => ("a draft stands alone", _pr with { IsDraft = true, HasConflicts = true }, StatusKind.Neutral, ["A draft that Noor Sample has not published yet"]);
        yield return () => ("my draft", _pr with { IsDraft = true, CreatedByMe = true }, StatusKind.Neutral, ["Your draft, not published yet"]);
        yield return () => ("abandoned stands alone", _pr with { State = PullRequestState.Abandoned, HasConflicts = true, IsDraft = true, ClosedAt = _closed }, StatusKind.Neutral, ["Abandoned on 12 Dec 2026"]);
        yield return () => ("completed, no time", _approved with { State = PullRequestState.Completed }, StatusKind.Succeeded, ["Completed"]);
    }

    [Test]
    [MethodDataSource(nameof(Cases))]
    public async Task What_needs_attention_first(string name, PullRequestSnapshot pr, StatusKind? status, string[] lines)
    {
        var box = PullRequestAttention.Of(pr, PullRequestPresenter.Checks(pr), _now);

        await Assert.That(box?.Lines ?? []).IsEquivalentTo(lines, CollectionOrdering.Matching).Because(name);
        await Assert.That(box?.Status).IsEqualTo(status).Because(name);
    }

    [Test]
    public async Task The_queue_pages_words_always_show_after_what_stops_it()
    {
        var queue = new PullRequestQueueWords(StatusKind.Running, "Car 2: inspection under way", "orders-api → main", true);
        var stopped = Votes(("Ivo Sample", -10, false)) with { HasConflicts = true, Checks = [Check("CI", CheckState.Failed)] };

        var alone = PullRequestAttention.Of(_pr, [], _now, queue)!;
        var last = PullRequestAttention.Of(stopped, PullRequestPresenter.Checks(stopped), _now, queue)!;
        var closed = PullRequestAttention.Of(_pr with { State = PullRequestState.Completed }, [], _now, queue)!;

        await Assert.That((alone.Status, alone.Title, alone.Detail)).IsEqualTo((StatusKind.Running, "Car 2: inspection under way", "orders-api → main"));
        await Assert.That(last.Lines).IsEquivalentTo(
            ["Merge conflicts with main", "Required check failed: CI", "Car 2: inspection under way · orders-api → main"], CollectionOrdering.Matching);
        await Assert.That(closed.Lines).IsEquivalentTo(["Completed", "Car 2: inspection under way · orders-api → main"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_reviewers_heading_counts_people_and_a_group_only_when_no_person_approved()
    {
        ReviewerSnapshot person = new("Ivo Sample", 10, false, false, false), group = new("Orders team", 10, true, true, false);

        await Assert.That(PullRequestPresenter.ApprovedText(_pr with { Reviewers = [person, group] })).IsEqualTo("1 approved");
        await Assert.That(PullRequestPresenter.ApprovedText(_pr with { Reviewers = [group] })).IsEqualTo("1 approved");
        await Assert.That(PullRequestPresenter.ApprovedText(_pr with { Reviewers = [person with { Vote = -5 }, person with { HasDeclined = true }] })).IsNull();
    }

    private static readonly DateTimeOffset _closed = DateTimeOffset.Parse("2026-12-12T12:00:00Z", CultureInfo.InvariantCulture);

    private static CheckSnapshot Check(string name, CheckState state, bool required = true) => new(name, state, null, required);

    private static PullRequestSnapshot Votes(params (string Name, int Vote, bool IsMe)[] votes) =>
        _pr with { ReviewState = ReviewState.ChangesRequested, Reviewers = [.. votes.Select(v => new ReviewerSnapshot(v.Name, v.Vote, false, false, v.IsMe))] };
}
