using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>Each action against the default fixtures: when it applies, what the dialog shows, and what it sends.</summary>
public class PullRequestActionsTests
{
    private const string Base = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/git/repositories/";
    private static readonly Guid _me = DefaultFixtures.Me;
    private static readonly AutoCompleteDefaults _defaults = AutoCompleteDefaults.Default;

    [Test]
    public async Task Every_vote_applies_to_my_own_pull_request_and_only_the_vote_I_already_gave_is_off()
    {
        var mine = Snapshot.Sample(mine: true);
        var reviewed = Snapshot.Sample() with { MyVote = 10 };

        foreach (var vote in new[] { PullRequestVote.Approve, PullRequestVote.ApproveWithSuggestions, PullRequestVote.WaitForAuthor, PullRequestVote.Reject })
        {
            await Assert.That(VotePullRequest.Check(mine, vote).CanRun).IsTrue();
        }

        await Assert.That(VotePullRequest.Check(mine with { MyVote = 10 }, PullRequestVote.Reset).CanRun).IsTrue();
        await Assert.That(VotePullRequest.Check(reviewed, PullRequestVote.Approve).Reason).IsEqualTo("Your vote is already: approved.");
        await Assert.That(VotePullRequest.Check(reviewed, PullRequestVote.Reject).CanRun).IsTrue();
        await Assert.That(VotePullRequest.Check(reviewed, PullRequestVote.Reset).CanRun).IsTrue();
        await Assert.That(VotePullRequest.Check(Snapshot.Sample(), PullRequestVote.Reset).Reason).IsEqualTo("You have not voted on this pull request.");
    }

    [Test]
    [Arguments(PullRequestVote.Approve, 10, "Approve !4830?", false)]
    [Arguments(PullRequestVote.ApproveWithSuggestions, 5, "Approve !4830 with suggestions?", false)]
    [Arguments(PullRequestVote.WaitForAuthor, -5, "Wait for the author on !4830?", false)]
    [Arguments(PullRequestVote.Reject, -10, "Reject !4830?", true)]
    [Arguments(PullRequestVote.Reset, 0, "Reset your vote on !4830?", false)]
    public async Task A_vote_shows_the_request_it_sends_and_sends_exactly_that(PullRequestVote vote, int number, string title, bool destructive)
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4830);
        var refreshed = 0;

        var action = VotePullRequest.Create(fixtures.Connection, pr, _me, vote, () => refreshed++);

        var url = $"{Base}5a3c1e00-0000-4000-8000-000000000503/pullRequests/4830/reviewers/{_me}?api-version=7.1";
        await Assert.That(action.Title).IsEqualTo(title);
        await Assert.That(action.IsDestructive).IsEqualTo(destructive);
        await Assert.That(action.Consequence).Contains("Azure DevOps");
        await Assert.That(action.Details).IsEqualTo($"PUT {url}\n{{\"vote\":{number}}}");
        await Assert.That(action.Subject).IsEqualTo("search-indexer · Index work item tags for faster search");

        var outcome = await RunConfirmedAsync(action);

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PUT", url, $"{{\"vote\":{number}}}")]);
    }

    [Test]
    public async Task Approving_my_own_pull_request_says_when_the_branch_does_not_count_my_vote()
    {
        using var fixtures = new DefaultFixtures();
        var uncounted = await FindAsync(fixtures, 4821);
        var counted = await FindAsync(fixtures, 4817);
        var noSetting = await FindAsync(fixtures, 4809);

        await Assert.That(uncounted.CreatedByMe).IsTrue();
        await Assert.That(uncounted.CreatorVoteCounts).IsFalse();
        await Assert.That(counted.CreatorVoteCounts).IsTrue();
        await Assert.That(noSetting.CreatorVoteCounts).IsNull();

        const string Note = "recorded but does not count toward the required reviewers";
        var approve = VotePullRequest.Create(fixtures.Connection, uncounted, _me, PullRequestVote.Approve, null);
        await Assert.That(approve.Consequence).IsEqualTo(
            $"Your approval is sent to Azure DevOps and shows on the pull request. Your vote is recorded but does not count toward the required reviewers on {uncounted.TargetBranch}.");
        await Assert.That(VotePullRequest.Create(fixtures.Connection, uncounted, _me, PullRequestVote.ApproveWithSuggestions, null).Consequence).Contains(Note);
        await Assert.That(VotePullRequest.Create(fixtures.Connection, uncounted, _me, PullRequestVote.Reject, null).Consequence).DoesNotContain(Note);
        await Assert.That(VotePullRequest.Create(fixtures.Connection, counted, _me, PullRequestVote.Approve, null).Consequence).DoesNotContain(Note);
        await Assert.That(VotePullRequest.Create(fixtures.Connection, noSetting, _me, PullRequestVote.Approve, null).Consequence).DoesNotContain(Note);

        // Someone else's pull request on a branch that does not count the creator's vote: my vote counts.
        var others = Snapshot.Sample() with { CreatorVoteCounts = false };
        await Assert.That(VotePullRequest.OwnApprovalNote(others)).IsEmpty();
    }

    [Test]
    public async Task A_vote_on_my_own_pull_request_is_the_same_put_to_my_reviewer_entry()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4821);

        var outcome = await RunConfirmedAsync(VotePullRequest.Create(fixtures.Connection, pr, _me, PullRequestVote.Approve, null));

        var url = $"{Base}5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/reviewers/{_me}?api-version=7.1";
        await Assert.That(outcome).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PUT", url, "{\"vote\":10}")]);
    }

    [Test]
    public async Task Auto_complete_is_off_on_a_draft_and_when_already_set()
    {
        await Assert.That(SetAutoComplete.Check(Snapshot.Sample(mine: true) with { IsDraft = true }).Reason)
            .IsEqualTo("A draft cannot auto-complete; publish it first.");
        await Assert.That(SetAutoComplete.Check(Snapshot.Sample(mine: true) with { AutoCompleteSetBy = "Alex Example" }).Reason)
            .IsEqualTo("Auto-complete is already set by Alex Example.");
        await Assert.That(SetAutoComplete.Check(Snapshot.Sample(mine: true)).CanRun).IsTrue();
        await Assert.That(CancelAutoComplete.Check(Snapshot.Sample(mine: true)).Reason).IsEqualTo("Auto-complete is not set.");
        await Assert.That(CancelAutoComplete.Check(Snapshot.Sample(mine: true) with { AutoCompleteSetBy = "Alex Example" }).CanRun).IsTrue();
    }

    [Test]
    public async Task Set_auto_complete_keeps_the_pull_requests_own_options_with_the_strategy_to_send()
    {
        var own = Snapshot.Sample(mine: true) with { Completion = new CompletionSettings(PullRequestMergeStrategy.Rebase, false, null) };

        await Assert.That(SetAutoComplete.Options(own, PullRequestMergeStrategy.Squash, _defaults))
            .IsEqualTo(new GitPullRequestCompletionOptions(PullRequestMergeStrategy.Squash, false, null));
        await Assert.That(SetAutoComplete.Options(Snapshot.Sample(mine: true), PullRequestMergeStrategy.Rebase, _defaults))
            .IsEqualTo(new GitPullRequestCompletionOptions(PullRequestMergeStrategy.Rebase, true, false));
        await Assert.That(SetAutoComplete.Strategy(own, PullRequestMergeStrategy.Squash)!.Strategy).IsEqualTo(PullRequestMergeStrategy.Rebase);
        await Assert.That(SetAutoComplete.Strategy(own with { Completion = own.Completion! with { MergeStrategy = null } }, null)).IsNull();
    }

    [Test]
    public async Task Without_a_profile_or_a_policy_set_auto_complete_asks_how_to_merge_and_sends_nothing_before_the_choice()
    {
        using var fixtures = new DefaultFixtures(profile: p => p with { PullRequests = null });
        var pr = await FindAsync(fixtures, 4809);
        var action = SetAutoComplete.Create(fixtures.Connection, pr, _me, _defaults, null);
        var form = (AutoCompleteForm)action.Form!;
        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);

        await Assert.That(action.Title).IsEqualTo("Set auto-complete on !4809?");
        await Assert.That(action.Consequence).DoesNotContain("Merge strategy");
        await Assert.That(form.Ways.Select(w => w.Name))
            .IsEquivalentTo(["Merge (no fast-forward)", "Squash commit", "Rebase and fast-forward", "Semi-linear merge"], CollectionOrdering.Matching);
        await Assert.That(form.Way).IsNull();
        await Assert.That(form.Requests).IsEmpty();
        await Assert.That(form.IsReady).IsFalse();
        await Assert.That(form.Problem).IsEqualTo("Choose a merge strategy first.");
        await Assert.That(form.Why).IsEqualTo($"Neither the pull request, a policy on {pr.TargetBranch} nor a team profile says how to merge it.");

        // Confirm (and whoever else calls the send) does nothing before the choice.
        pipeline.Confirm();
        await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(pipeline.IsConfirming).IsTrue();
        await Assert.That(fixtures.Bodies).IsEmpty();

        await Assert.That(form.Fill("merge-strategy:fast")).IsFalse();
        await Assert.That(form.Fill("merge-strategy:squash")).IsTrue();
        await Assert.That(form.Fill("merge-strategy:rebaseMerge")).IsTrue();
        var url = $"{Base}5a3c1e00-0000-4000-8000-000000000501/pullRequests/4809?api-version=7.1";
        var body = $"{{\"autoCompleteSetBy\":{{\"id\":\"{_me}\"}},\"completionOptions\":{{\"mergeStrategy\":\"rebaseMerge\",\"deleteSourceBranch\":true,\"transitionWorkItems\":false}}}}";
        await Assert.That(pipeline.PendingDetails).IsEqualTo($"PATCH {url}\n{body}");

        pipeline.Confirm();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PATCH", url, body)]);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Auto-complete set on !4809 (semi-linear merge).");
    }

    [Test]
    public async Task A_policy_that_allows_several_leaves_only_those_to_choose()
    {
        using var fixtures = new DefaultFixtures(profile: p => p with { PullRequests = null });
        var pr = await FindAsync(fixtures, 4809) with { MergePolicy = new MergeStrategyPolicy(true, false, true, false) };

        var form = (AutoCompleteForm)SetAutoComplete.Create(fixtures.Connection, pr, _me, _defaults, null).Form!;

        await Assert.That(form.Ways.Select(w => w.Strategy))
            .IsEquivalentTo([PullRequestMergeStrategy.Squash, PullRequestMergeStrategy.Rebase], CollectionOrdering.Matching);
        await Assert.That(form.Fill("merge-strategy:noFastForward")).IsFalse();
        await Assert.That(form.Way).IsNull();
    }

    [Test]
    public async Task Set_auto_complete_shows_the_patch_it_sends_and_sends_exactly_that()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4817);

        var action = SetAutoComplete.Create(fixtures.Connection, pr, _me, _defaults, null);

        var url = $"{Base}5a3c1e00-0000-4000-8000-000000000502/pullRequests/4817?api-version=7.1";
        var body = $"{{\"autoCompleteSetBy\":{{\"id\":\"{_me}\"}},\"completionOptions\":{{\"mergeStrategy\":\"squash\",\"deleteSourceBranch\":true,\"transitionWorkItems\":false}}}}";
        await Assert.That(action.Title).IsEqualTo("Set auto-complete on !4817?");
        await Assert.That(action.Consequence).Contains("Then feature/decimal-totals is deleted and linked work items are left as they are (your defaults in Settings).");
        await Assert.That(action.Consequence).EndsWith(
            "Merge strategy: Squash commit (allowed by the merge strategy policy on main). It joins the merge queue of billing-web → main. Boarding is always by the last car.");
        await Assert.That(action.Details).IsEqualTo($"PATCH {url}\n{body}");
        // The subject names no option: a named option without "on" or "off" reads as on.
        await Assert.That(action.Subject).IsEqualTo("billing-web · feature/decimal-totals → main");

        await Assert.That(await RunConfirmedAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PATCH", url, body)]);
    }

    [Test]
    public async Task Set_auto_complete_uses_my_settings_when_the_pull_request_has_no_options_of_its_own()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4817);
        await Assert.That(pr.Completion).IsNull();

        var keep = SetAutoComplete.Create(fixtures.Connection, pr, _me, new AutoCompleteDefaults(DeleteSourceBranch: false), null);
        var complete = SetAutoComplete.Create(fixtures.Connection, pr, _me, new AutoCompleteDefaults(TransitionWorkItems: true), null);

        await Assert.That(keep.Details).Contains("\"deleteSourceBranch\":false,\"transitionWorkItems\":false");
        await Assert.That(keep.Consequence).Contains("Then feature/decimal-totals is kept and linked work items are left as they are (your defaults in Settings).");
        await Assert.That(keep.Subject).DoesNotContain("linked work items");
        await Assert.That(complete.Details).Contains("\"deleteSourceBranch\":true,\"transitionWorkItems\":true");
        await Assert.That(complete.Consequence).Contains("Then feature/decimal-totals is deleted and linked work items move on to their next state");
    }

    [Test]
    public async Task A_pull_requests_own_completion_options_win_over_my_settings()
    {
        var own = Snapshot.Sample(mine: true) with { Completion = new CompletionSettings(PullRequestMergeStrategy.Squash, false, true) };
        var mine = new AutoCompleteDefaults(DeleteSourceBranch: true, TransitionWorkItems: false);

        var options = SetAutoComplete.Options(own, PullRequestMergeStrategy.Squash, mine);

        await Assert.That(options).IsEqualTo(new GitPullRequestCompletionOptions(PullRequestMergeStrategy.Squash, false, true));
        await Assert.That(SetAutoComplete.AfterMerge(own, options))
            .IsEqualTo(
                "Then feature/retry is kept and linked work items move on to their next state (such as Resolved or Closed) (the pull request's own options).");
    }

    [Test]
    public async Task Set_auto_complete_without_a_policy_sends_the_profiles_default()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4809);

        var action = SetAutoComplete.Create(fixtures.Connection, pr, _me, _defaults, null);

        var url = $"{Base}5a3c1e00-0000-4000-8000-000000000501/pullRequests/4809?api-version=7.1";
        var body = $"{{\"autoCompleteSetBy\":{{\"id\":\"{_me}\"}},\"completionOptions\":{{\"mergeStrategy\":\"squash\",\"deleteSourceBranch\":true,\"transitionWorkItems\":false}}}}";
        await Assert.That(pr.MergePolicy).IsNull();
        await Assert.That(action.Consequence).Contains("Merge strategy: Squash commit (the team profile's default).");
        await Assert.That(await RunConfirmedAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PATCH", url, body)]);
    }

    [Test]
    public async Task Cancel_auto_complete_sends_an_empty_id()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4821);

        var action = CancelAutoComplete.Create(fixtures.Connection, pr, null);

        var url = $"{Base}5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821?api-version=7.1";
        const string body = "{\"autoCompleteSetBy\":{\"id\":\"00000000-0000-0000-0000-000000000000\"}}";
        await Assert.That(action.Title).IsEqualTo("Cancel auto-complete on !4821?");
        await Assert.That(action.Consequence).Contains("set by Alex Example");
        await Assert.That(action.Details).IsEqualTo($"PATCH {url}\n{body}");

        await Assert.That(await RunConfirmedAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PATCH", url, body)]);
    }

    [Test]
    public async Task Publish_applies_to_my_draft_only_and_mark_as_draft_to_my_published_pull_request_only()
    {
        var myDraft = Snapshot.Sample(mine: true) with { IsDraft = true };
        var theirDraft = Snapshot.Sample() with { IsDraft = true };
        var mine = Snapshot.Sample(mine: true);
        var theirs = Snapshot.Sample();

        await Assert.That(PublishPullRequest.Check(myDraft).CanRun).IsTrue();
        await Assert.That(PublishPullRequest.Check(theirDraft).Reason).IsEqualTo("Only the author publishes a draft; Noor Sample opened this one.");
        await Assert.That(PublishPullRequest.Check(mine).Reason).IsEqualTo("It is already published.");
        await Assert.That(MarkPullRequestAsDraft.Check(mine).CanRun).IsTrue();
        await Assert.That(MarkPullRequestAsDraft.Check(theirs).Reason)
            .IsEqualTo("Only the author marks a pull request as a draft; Noor Sample opened this one.");
        await Assert.That(MarkPullRequestAsDraft.Check(myDraft).Reason).IsEqualTo("It is already a draft.");
    }

    [Test]
    public async Task Votes_are_off_on_a_draft_as_in_Azure_DevOps()
    {
        var myDraft = Snapshot.Sample(mine: true) with { IsDraft = true };
        var theirDraft = Snapshot.Sample() with { IsDraft = true };

        foreach (var vote in Enum.GetValues<PullRequestVote>())
        {
            await Assert.That(VotePullRequest.Check(myDraft, vote).Reason).IsEqualTo("Voting is off on a draft; publish it first.");
            await Assert.That(VotePullRequest.Check(theirDraft, vote).Reason).IsEqualTo("Voting is off on a draft until Noor Sample publishes it.");
        }
    }

    [Test]
    public async Task Publish_shows_the_patch_it_sends_and_sends_exactly_that()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4802);
        var refreshed = 0;

        var action = PublishPullRequest.Create(fixtures.Connection, pr, () => refreshed++);

        var url = $"{Base}5a3c1e00-0000-4000-8000-000000000503/pullRequests/4802?api-version=7.1";
        const string body = "{\"isDraft\":false}";
        await Assert.That(pr.IsDraft).IsTrue();
        await Assert.That(action.Title).IsEqualTo("Publish !4802?");
        await Assert.That(action.IsDestructive).IsFalse();
        await Assert.That(action.ConfirmText).IsEqualTo("Publish");
        await Assert.That(action.Consequence).Contains("required reviewers of main are added and notified");
        await Assert.That(action.Consequence).Contains("required checks and policies start to apply");
        await Assert.That(action.Details).IsEqualTo($"PATCH {url}\n{body}");

        await Assert.That(await RunConfirmedAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PATCH", url, body)]);
    }

    [Test]
    public async Task Mark_as_draft_shows_the_patch_it_sends_and_says_votes_go()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4809);
        var withAutoComplete = await FindAsync(fixtures, 4821);

        var action = MarkPullRequestAsDraft.Create(fixtures.Connection, pr, null);

        var url = $"{Base}5a3c1e00-0000-4000-8000-000000000501/pullRequests/4809?api-version=7.1";
        const string body = "{\"isDraft\":true}";
        await Assert.That(action.Title).IsEqualTo("Mark !4809 as a draft?");
        await Assert.That(action.Consequence).Contains("Every vote on it is removed");
        await Assert.That(action.Consequence).DoesNotContain("Auto-complete");
        await Assert.That(MarkPullRequestAsDraft.Consequence(withAutoComplete)).Contains("Auto-complete is set (by Alex Example) but cannot complete a draft");
        await Assert.That(action.Details).IsEqualTo($"PATCH {url}\n{body}");

        await Assert.That(await RunConfirmedAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PATCH", url, body)]);
    }

    [Test]
    public async Task Open_in_browser_needs_no_confirmation_and_uses_the_repository_web_url()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4830);
        var pipeline = new ActionPipeline();

        var outcome = await pipeline.RunAsync(OpenInBrowser.Create(fixtures.Connection, pr, fixtures.Launcher));

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Launcher.Opened.Single().AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/search-indexer/pullrequest/4830");
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task Open_in_browser_builds_the_url_without_a_web_url_and_reports_a_browser_that_did_not_open()
    {
        using var fixtures = new DefaultFixtures();
        var pr = Snapshot.Sample() with { RepositoryWebUrl = null, Repository = "Åland repo" };
        fixtures.Launcher.Succeeds = false;
        var pipeline = new ActionPipeline();

        var outcome = await pipeline.RunAsync(OpenInBrowser.Create(fixtures.Connection, pr, fixtures.Launcher));

        await Assert.That(fixtures.Launcher.Opened.Single().AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/%C3%85land%20repo/pullrequest/42");
        await Assert.That(outcome).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).Contains("The browser did not open");
    }

    private static async Task<PullRequestSnapshot> FindAsync(DefaultFixtures fixtures, int id)
    {
        var created = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        var reviewing = await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);
        return created.Items.Concat(reviewing.Items).Single(p => p.Id == id);
    }

    private static async Task<ActionOutcome> RunConfirmedAsync(ActionRequest action)
    {
        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Confirm();
        return await running;
    }
}
