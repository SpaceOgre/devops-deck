using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Lists;

/// <summary>"Ready to complete" and "stuck", from a pull request as the lists read it.</summary>
public sealed class ReadyToCompleteTests
{
    private static async Task<PullRequestSnapshot> GoodAsync()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.PullRequest(4821);
        await page.OpenAsync();
        var read = page.Details.Value!.Snapshot;
        var pr = read with
        {
            CreatedByMe = true,
            IsDraft = false,
            State = PullRequestState.Active,
            DetailsLoaded = true,
            DetailsReadAt = null,
            AutoCompleteSetBy = null,
            MergeQueue = null,
            MergesCleanly = true,
            HasConflicts = false,
            ReviewState = ReviewState.Approved,
            UnresolvedComments = 0,
            Checks = [read.Checks[0] with { State = CheckState.Succeeded, IsBlocking = true, IsExpired = false }],
        };
        return pr with { ChecksSummary = PullRequestRules.ChecksSummary(pr.Checks) };
    }

    [Test]
    public async Task With_everything_read_and_nothing_in_the_way_it_is_ready()
    {
        var good = await GoodAsync();
        await Assert.That(PullRequestRow.ReadyToComplete(good)).IsTrue();
        await Assert.That(PullRequestRow.Of(good).Stop).IsNull();

        // An optional check that failed does not stop it.
        var optional = good with { Checks = [.. good.Checks, good.Checks[0] with { State = CheckState.Failed, IsBlocking = false }] };
        await Assert.That(PullRequestRow.ReadyToComplete(optional)).IsTrue();
    }

    [Test]
    public async Task Anything_missing_or_in_the_way_means_it_is_not_said()
    {
        var good = await GoodAsync();
        var check = good.Checks[0];
        PullRequestSnapshot[] not =
        [
            good with { CreatedByMe = false },
            good with { IsDraft = true },
            good with { State = PullRequestState.Completed },
            good with { DetailsLoaded = false },
            good with { DetailsReadAt = DateTimeOffset.UnixEpoch },
            good with { AutoCompleteSetBy = "Sam Sample" },
            good with { MergeQueue = new MergeQueuePlace(1, "waiting", false) },
            good with { MergesCleanly = null },
            good with { MergesCleanly = false },
            good with { HasConflicts = true },
            good with { ReviewState = ReviewState.Waiting },
            good with { ReviewState = ReviewState.ChangesRequested },
            good with { UnresolvedComments = null },
            good with { UnresolvedComments = 1 },
            good with { Checks = [check with { State = CheckState.Running }] },
            good with { Checks = [check with { State = CheckState.Waiting }] },
            good with { Checks = [check with { State = CheckState.Failed }] },
            good with { Checks = [check with { State = CheckState.None }] },
            good with { Checks = [check with { IsExpired = true }] },
        ];
        await Assert.That(not.Count(PullRequestRow.ReadyToComplete)).IsEqualTo(0);
    }

    [Test]
    public async Task Stuck_is_conflicts_then_failed_checks_then_changes_requested_and_never_a_draft()
    {
        var good = await GoodAsync();
        var failed = good with { Checks = [good.Checks[0] with { State = CheckState.Failed }], ChecksSummary = CheckState.Failed };
        var waits = good with { ReviewState = ReviewState.ChangesRequested, Reviewers = [new("Noor Sample", -5, true, false, false)] };
        var rejected = waits with { Reviewers = [new("Noor Sample", -10, true, false, false)] };

        await Assert.That(PullRequestRow.Of(failed with { HasConflicts = true }).Stop).IsEqualTo(PullRequestStop.Conflicts);
        await Assert.That(PullRequestRow.Of(failed).Stop).IsEqualTo(PullRequestStop.ChecksFailed);
        var expired = waits with { Checks = [good.Checks[0] with { IsExpired = true }] };
        await Assert.That(PullRequestRow.Of(expired).Stop).IsEqualTo(PullRequestStop.ChecksExpired);
        await Assert.That(PullRequestRow.Of(expired with { Checks = [expired.Checks[0] with { IsBlocking = false }] }).Stop).IsEqualTo(PullRequestStop.WaitsForAuthor);
        await Assert.That(PullRequestRow.Of(waits).Stop).IsEqualTo(PullRequestStop.WaitsForAuthor);
        await Assert.That(PullRequestRow.Of(rejected).Stop).IsEqualTo(PullRequestStop.Rejected);
        await Assert.That(PullRequestRow.Of(failed with { IsDraft = true }).Stop).IsNull();
        await Assert.That(PullRequestRow.Of(failed with { CreatedByMe = false }).Stop).IsNull();

        // Only optional ones failed, and only others are waited for: not stuck.
        var optional = good with { Checks = [good.Checks[0] with { State = CheckState.Failed, IsBlocking = false }], ReviewState = ReviewState.Waiting };
        await Assert.That(PullRequestRow.Of(optional with { ChecksSummary = PullRequestRules.ChecksSummary(optional.Checks) }).Stop).IsNull();
    }
}
