using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The reviewer flag against the default fixtures: what is shown (the row, the pane's reviewers, the filter), Flag and
/// Remove flag sent at once with Undo when Alex Example reviews the pull request, and Flag asked first when it would add
/// Alex as an optional reviewer. Alex flagged !4826 and !4833; Noor Sample flagged !4821; Alex reviews !4824 unflagged and
/// does not review !4851.
/// </summary>
public class FlagPullRequestTests
{
    private const string Repo502 = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000502";

    [Test]
    public async Task The_list_s_flags_are_read_and_mine_is_known()
    {
        using var fixtures = new DefaultFixtures();

        var all = await AllAsync(fixtures);

        await Assert.That(all.Where(p => p.FlaggedByMe).Select(p => p.Id).Order()).IsEquivalentTo([4826, 4833], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(all.Single(p => p.Id == 4821).Reviewers.Single(r => r.IsFlagged).Name).IsEqualTo("Noor Sample");
        await Assert.That(all.Single(p => p.Id == 4821).FlaggedByMe).IsFalse();
    }

    [Test]
    public async Task The_pane_shows_a_flag_on_every_reviewer_who_flagged_with_a_tooltip_in_words()
    {
        using var fixtures = new DefaultFixtures();
        var all = await AllAsync(fixtures);

        var mine = PullRequestPresenter.Reviewers(all.Single(p => p.Id == 4826));
        var theirs = PullRequestPresenter.Reviewers(all.Single(p => p.Id == 4821));

        await Assert.That(mine.Single(r => r.IsFlagged).FlagTip).IsEqualTo("You flagged this pull request (Azure DevOps' reviewer flag: marked for attention).");
        await Assert.That(theirs.Single(r => r.IsFlagged).FlagTip).IsEqualTo("Noor Sample flagged this pull request (Azure DevOps' reviewer flag: marked for attention).");
        await Assert.That(theirs.Count(r => r.IsFlagged)).IsEqualTo(1);
    }

    [Test]
    public async Task A_declined_reviewer_is_said_in_the_pane()
    {
        var pr = Snapshot.Sample() with { Reviewers = [new ReviewerSnapshot("Robin Sample", 0, false, false, false, HasDeclined: true)] };

        await Assert.That(PullRequestPresenter.Reviewers(pr).Single().Metadata).IsEqualTo("No vote · optional · declined");
    }

    [Test]
    public async Task Flag_on_a_pull_request_I_review_is_sent_at_once_and_undo_removes_it()
    {
        using var fixtures = new DefaultFixtures();
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4824);
        var pipeline = new ActionPipeline();
        var refreshed = 0;

        var action = FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, () => refreshed++);

        await Assert.That(FlagPullRequest.CheckFlag(pr).CanRun).IsTrue();
        await Assert.That(FlagPullRequest.CheckRemove(pr).Reason).IsEqualTo("You have not flagged it.");
        await Assert.That(action.Kind).IsEqualTo(ActionKind.Direct);
        await Assert.That(await pipeline.RunAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Flagged !4824.");
        await Assert.That(fixtures.Bodies.Single()).IsEqualTo(("PATCH", $"{Repo502}/pullRequests/4824/reviewers/5a3c1e00-0000-4000-8000-000000000001?api-version=7.1", """{"isFlagged":true}"""));
        await Assert.That(refreshed).IsEqualTo(1);

        pipeline.RunFollowUp();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Removed your flag from !4824.");
        await Assert.That(fixtures.Bodies[^1].Body).IsEqualTo("""{"isFlagged":false}""");
        await Assert.That(pipeline.PendingUndo).IsNotNull();
    }

    [Test]
    public async Task Remove_flag_is_sent_at_once_and_never_sends_the_vote()
    {
        using var fixtures = new DefaultFixtures();
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4826);
        var pipeline = new ActionPipeline();

        await Assert.That(FlagPullRequest.CheckFlag(pr).Reason).IsEqualTo("You flagged it already.");
        await Assert.That(FlagPullRequest.CheckRemove(pr).CanRun).IsTrue();
        await Assert.That(await pipeline.RunAsync(FlagPullRequest.Remove(fixtures.Connection, pr, DefaultFixtures.Me, null))).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Removed your flag from !4826.");
        await Assert.That(fixtures.Bodies.Single().Method).IsEqualTo("PATCH");
        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo("""{"isFlagged":false}""");
    }

    [Test]
    public async Task A_declined_reviewer_flags_only_the_flag_and_is_told_they_still_decline()
    {
        using var fixtures = new DefaultFixtures();
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4824);
        pr = pr with { Reviewers = [.. pr.Reviewers.Select(r => r.IsMe ? r with { HasDeclined = true } : r)] };
        var pipeline = new ActionPipeline();

        await pipeline.RunAsync(FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null));

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Flagged !4824. You still decline to review it.");
        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo("""{"isFlagged":true}""");
    }

    [Test]
    public async Task An_answer_that_does_not_carry_the_flag_sent_offers_no_undo()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/4824/reviewers/", StringComparison.Ordinal)
            ? body.Replace("\"isFlagged\": true", "\"isFlagged\": false", StringComparison.Ordinal)
            : body;
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4824);
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null))).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Sent, but Azure DevOps answered that your flag on !4824 is not set, not what was sent; so Undo is not offered.");
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task Flag_on_a_pull_request_I_do_not_review_asks_first_and_adds_me_as_an_optional_reviewer()
    {
        using var fixtures = new DefaultFixtures();
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4851);

        var action = FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null);

        await Assert.That(action.RequiresConfirmation).IsTrue();
        await Assert.That(action.Name).IsEqualTo("flag");
        await Assert.That(action.Title).IsEqualTo("Flag !4851 and become a reviewer?");
        await Assert.That(action.Consequence).IsEqualTo(
            "You are not a reviewer of this pull request by name (a team of yours does not count), so Flag adds you personally as an optional reviewer, with no vote and the flag set. "
            + "Remove flag later clears only the flag: you stay a reviewer until you remove yourself in Azure DevOps.");
        await Assert.That(action.Details).StartsWith($"PUT {Repo502}/pullRequests/4851/reviewers/5a3c1e00-0000-4000-8000-000000000001?api-version=7.1\n" + """{"vote":0,"isFlagged":true}""");

        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Added you to !4851 as an optional reviewer, flagged.");
        await Assert.That(pipeline.PendingUndo).IsNull();
        var sent = fixtures.Requests.Where(r => r.Contains("/4851/reviewers", StringComparison.Ordinal)).Select(r => r.Split('?')[0]).ToList();
        await Assert.That(sent).IsEquivalentTo(
            [
                "GET Sample Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000502/pullRequests/4851/reviewers",
                "PUT Sample Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000502/pullRequests/4851/reviewers/5a3c1e00-0000-4000-8000-000000000001",
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_I_became_a_reviewer_since_the_list_nothing_unseen_is_sent_and_I_am_told_to_press_flag_again()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.EndsWith("/4851/reviewers?api-version=7.1", StringComparison.Ordinal)
            ? """{"count":1,"value":[{"id":"5a3c1e00-0000-4000-8000-000000000001","displayName":"Alex Example","vote":10}]}"""
            : body;
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4851);
        var log = new MemoryLog();
        var pipeline = new ActionPipeline { Log = log };
        var refreshed = 0;
        var running = pipeline.RunAsync(FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, () => refreshed++));
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.NotSent);

        await Assert.That(pipeline.LastResult!.Succeeded).IsFalse();
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("You are a reviewer of !4851 now, so nothing was sent: press Flag again to flag it.");
        await Assert.That(pipeline.PendingUndo).IsNull();
        await Assert.That(fixtures.Bodies).IsEmpty();
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(log.Lines).IsEquivalentTo(["Info action: flag: not sent."]);
    }

    [Test]
    public async Task The_reviewers_read_in_another_case_still_finds_me()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.EndsWith("/4851/reviewers?api-version=7.1", StringComparison.Ordinal)
            ? """{"count":1,"value":[{"id":"5A3C1E00-0000-4000-8000-000000000001","displayName":"Alex Example","vote":0}]}"""
            : body;
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4851);
        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null));
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    [Arguments(System.Net.HttpStatusCode.Forbidden)]
    [Arguments(System.Net.HttpStatusCode.InternalServerError)]
    public async Task A_failed_reviewers_read_sends_no_put(System.Net.HttpStatusCode status)
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains("/4851/reviewers", StringComparison.Ordinal) ? status : null;
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4851);
        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null));
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task A_reviewers_read_cancelled_sends_no_put()
    {
        using var fixtures = new DefaultFixtures();
        var held = new TaskCompletionSource();
        var reached = new TaskCompletionSource();
        fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("/4851/reviewers", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            reached.TrySetResult();
            return held.Task;
        };
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4851);
        var pipeline = new ActionPipeline();
        using var cancel = new CancellationTokenSource();
        var running = pipeline.RunAsync(FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null), cancel.Token);
        pipeline.Confirm();

        // Cancelled while the reviewers read is in flight.
        await reached.Task;
        await cancel.CancelAsync();
        held.SetResult();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(fixtures.Requests.Any(r => r.StartsWith("PUT ", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task A_team_of_mine_as_reviewer_does_not_make_me_one_and_the_dialog_says_it_adds_me_personally()
    {
        using var fixtures = new DefaultFixtures();
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4851);
        pr = pr with { Reviewers = [.. pr.Reviewers, new ReviewerSnapshot("[Sample Project]\\Billing Team", 0, true, IsGroup: true, IsMe: false, IsFlagged: true)] };

        var action = FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null);

        await Assert.That(pr.FlaggedByMe).IsFalse();
        await Assert.That(action.RequiresConfirmation).IsTrue();
        await Assert.That(action.Consequence).Contains("adds you personally as an optional reviewer");
    }

    [Test]
    public async Task The_author_flagging_their_own_pull_request_is_asked_first_like_anyone_not_reviewing_it()
    {
        using var fixtures = new DefaultFixtures();
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4809);
        var pipeline = new ActionPipeline();

        var action = FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null);
        var running = pipeline.RunAsync(action);
        pipeline.Confirm();

        await Assert.That(pr.CreatedByMe).IsTrue();
        await Assert.That(action.RequiresConfirmation).IsTrue();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies.Single().Method).IsEqualTo("PUT");
    }

    [Test]
    public async Task An_answer_without_isFlagged_is_unknown_so_the_flag_is_said_sent_with_undo()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/4824/reviewers/", StringComparison.Ordinal)
            ? """{"id":"5a3c1e00-0000-4000-8000-000000000001","displayName":"Alex Example","vote":0}"""
            : body;
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4824);
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, null))).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Flagged !4824.");
        await Assert.That(pipeline.PendingUndo).IsNotNull();
    }

    [Test]
    public async Task A_list_with_a_null_isFlagged_reads_as_not_flagged()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => body.Replace("\"isFlagged\": true", "\"isFlagged\": null", StringComparison.Ordinal);

        var all = await AllAsync(fixtures);

        await Assert.That(all.Any(p => p.Reviewers.Any(r => r.IsFlagged))).IsFalse();
    }

    [Test]
    public async Task A_pull_request_I_no_longer_review_says_so_in_words_and_reads_again()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (method, uri) => method == "PATCH" && uri.Contains("/4824/reviewers/", StringComparison.Ordinal) ? System.Net.HttpStatusCode.NotFound : null;
        var pr = (await AllAsync(fixtures)).Single(p => p.Id == 4824);
        var pipeline = new ActionPipeline();
        var refreshed = 0;

        await Assert.That(await pipeline.RunAsync(FlagPullRequest.Flag(fixtures.Connection, pr, DefaultFixtures.Me, () => refreshed++))).IsEqualTo(ActionOutcome.Failed);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("You are no longer a reviewer of !4824, so the flag was not set. The list is read again.");
        await Assert.That(refreshed).IsEqualTo(1);
    }

    [Test]
    public async Task On_a_closed_pull_request_neither_runs()
    {
        var pr = Snapshot.Sample() with { State = PullRequestState.Completed };

        await Assert.That(FlagPullRequest.CheckFlag(pr).CanRun).IsFalse();
        await Assert.That(FlagPullRequest.CheckRemove(pr).CanRun).IsFalse();
    }

    [Test]
    public async Task G_flags_and_shift_G_removes_the_flag()
    {
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.G, Avalonia.Input.KeyModifiers.None)).IsEqualTo("flag");
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.G, Avalonia.Input.KeyModifiers.Shift)).IsEqualTo("remove-flag");
        await Assert.That(PullRequestActions.All).Contains(PullRequestActions.Flag);
        await Assert.That(PullRequestActions.All).Contains(PullRequestActions.RemoveFlag);
    }

    [Test]
    public async Task The_flagged_by_me_filter_keeps_only_mine_reads_from_an_action_and_shows_a_chip()
    {
        using var fixtures = new DefaultFixtures();
        var all = await AllAsync(fixtures);

        await Assert.That(PullRequestFilterRules.TryApply("flagged=yes", PullRequestFilter.None, out var filter)).IsTrue();

        await Assert.That(all.Where(p => PullRequestFilterRules.Matches(filter, p)).Select(p => p.Id).Order()).IsEquivalentTo([4826, 4833], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(PullRequestFilterRules.Chips(filter).Single().Label).IsEqualTo("Flagged by me");
        await Assert.That(filter.IsEmpty).IsFalse();
        await Assert.That(PullRequestFilterRules.TryApply("flagged=no", filter, out var off)).IsTrue();
        await Assert.That(off.IsEmpty).IsTrue();
        await Assert.That(PullRequestFilterRules.TryApply("flagged=maybe", filter, out _)).IsFalse();
    }

    private static async Task<IReadOnlyList<PullRequestSnapshot>> AllAsync(DefaultFixtures fixtures)
    {
        var all = await LoadPullRequests.AllActiveAsync(fixtures.Connection, null, CancellationToken.None);

        return all.Items;
    }
}
