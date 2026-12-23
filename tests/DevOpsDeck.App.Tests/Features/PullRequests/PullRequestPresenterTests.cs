using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

public class PullRequestPresenterTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);

    private static readonly MergeQueuePlace _asWritten = new(null, "Paused until the release freeze ends", false, IsAsWritten: true);

    private static PullRequestSnapshot InQueue(MergeQueuePlace queue) => Snapshot.Sample() with { MergeQueue = queue, AutoCompleteSetBy = "Noor Sample" };

    [Test]
    public async Task A_queue_status_in_its_own_words_is_a_neutral_queue_badge_and_a_line_under_the_title()
    {
        var pr = InQueue(_asWritten);

        var badge = PullRequestPresenter.RowBadges(pr, _now).Single(b => b.Text == "Queue");

        await Assert.That(badge.Tone).IsEqualTo(BadgeTone.Neutral);
        await Assert.That(badge.Compact).IsEqualTo("Q");
        await Assert.That(badge.Tip).IsEqualTo("Merge queue: Paused until the release freeze ends");
        await Assert.That(PullRequestPresenter.DescribeQueue(pr, _now)).IsEqualTo("Merge queue: Paused until the release freeze ends");
    }

    [Test]
    public async Task A_removal_is_in_the_failed_tone_once_auto_complete_is_cleared()
    {
        var removed = new MergeQueuePlace(null, "Taken off the train: the reason is in its thread", false, IsAsWritten: true, IsFailed: true)
        {
            Kind = MergeQueueStatusKind.Removed,
        };

        var badge = PullRequestPresenter.RowBadges(Snapshot.Sample() with { MergeQueue = removed }, _now).Single(b => b.Text == "Removed from queue");

        await Assert.That(badge.Tone).IsEqualTo(BadgeTone.Failed);
        await Assert.That(PullRequestPresenter.RowBadges(InQueue(removed), _now).Single(b => b.Text == "Queue").Tone).IsEqualTo(BadgeTone.Neutral);
    }

    [Test]
    public async Task A_parsed_place_keeps_the_queue_place_badge()
    {
        var badges = PullRequestPresenter.RowBadges(InQueue(new MergeQueuePlace(2, "inspection under way", false)), _now);

        await Assert.That(badges.Select(b => (b.Text, b.Tone))).Contains(("Queue 2nd", BadgeTone.Running));
        await Assert.That(badges.Any(b => b.Text == "Queue")).IsFalse();
    }

    [Test]
    public async Task Required_checks_passed_with_an_optional_failure_says_so_without_failing()
    {
        var pr = Snapshot.Sample() with
        {
            Checks = [new("CI", CheckState.Succeeded, "required", true), new("Work item linking", CheckState.Failed, "optional", false)],
            ChecksSummary = CheckState.Succeeded,
        };

        var badge = PullRequestPresenter.ChecksBadge(pr);

        await Assert.That(badge.Text).IsEqualTo("Checks passed · 1 optional failed");
        await Assert.That(badge.Tone).IsEqualTo(BadgeTone.Waiting);
        await Assert.That(badge.Tip).IsEqualTo("1 optional check failed: Work item linking");
        await Assert.That(PullRequestRules.RowStatus(pr)).IsEqualTo(StatusKind.Succeeded);
        await Assert.That(PullRequestPresenter.ToolTip(pr)).IsEqualTo($"{pr.Title}\n1 optional check failed: Work item linking");
        await Assert.That(PullRequestPresenter.Checks(pr)[^1]).IsEqualTo(new CheckRow("Work item linking", StatusKind.Failed, "failed · optional") { IsBlocking = false });
    }

    [Test]
    public async Task A_required_failure_is_checks_failed()
    {
        var pr = Snapshot.Sample() with
        {
            Checks = [new("CI", CheckState.Failed, "required", true), new("Lint", CheckState.Failed, "optional", false)],
            ChecksSummary = CheckState.Failed,
        };

        await Assert.That(PullRequestPresenter.ChecksBadge(pr)).IsEqualTo(new PullRequestBadge("Checks failed", BadgeTone.Failed));
    }

    [Test]
    public async Task Only_optional_checks_that_failed_show_as_a_warning()
    {
        var pr = Snapshot.Sample() with
        {
            Checks = [new("Lint", CheckState.Failed, "optional", false), new("Docs", CheckState.Failed, "optional", false)],
            ChecksSummary = CheckState.Waiting,
        };

        var badge = PullRequestPresenter.ChecksBadge(pr);

        await Assert.That(badge.Text).IsEqualTo("2 optional checks failed");
        await Assert.That(badge.Tone).IsEqualTo(BadgeTone.Waiting);
        await Assert.That(PullRequestRules.RowStatus(pr)).IsEqualTo(StatusKind.Waiting);
    }

    [Test]
    public async Task Without_optional_failures_the_tooltip_is_the_title()
    {
        var pr = Snapshot.Sample() with { Checks = [new("CI", CheckState.Succeeded, "required", true)], ChecksSummary = CheckState.Succeeded };

        await Assert.That(PullRequestPresenter.ToolTip(pr)).IsEqualTo(pr.Title);
        await Assert.That(PullRequestPresenter.ChecksBadge(pr)).IsEqualTo(new PullRequestBadge("Checks passed", BadgeTone.Succeeded));
    }
}
