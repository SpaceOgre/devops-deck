using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <remarks>
/// Runs on one thread with its own synchronization context, as the app's UI thread: the pages' sync sources then
/// apply their lists one at a time, as they do in the app, instead of from two pool threads at once.
/// </remarks>
[TestExecutor<DedicatedThreadExecutor>]
public class PullRequestViewModelTests
{
    [Test]
    public async Task A_row_shows_the_pull_request_in_words_and_badges()
    {
        var row = new PullRequestRowViewModel(42);
        var pr = Snapshot.Sample() with
        {
            HasConflicts = true,
            MergeQueue = new MergeQueuePlace(2, "inspection under way", false) { Sentence = "Car 2: inspection under way" },
            ReviewState = ReviewState.Approved,
            UnresolvedComments = 3,
            AutoCompleteSetBy = "Noor Sample",
            Checks = [new CheckSnapshot("sample CI", CheckState.Running, "required")],
            ChecksSummary = CheckState.Running,
            Reviewers = [new ReviewerSnapshot("Alex Example", 10, true, false, true), new ReviewerSnapshot("Reviewers", 0, false, true, false)],
        };

        row.Update(pr, pr.CreatedAt!.Value.AddHours(5));

        await Assert.That(row.IdText).IsEqualTo("!42");
        await Assert.That(row.Author).IsEqualTo("Noor Sample");
        await Assert.That(row.ShowsAuthor).IsTrue();
        await Assert.That(row.Repository).IsEqualTo("sample-repo");
        await Assert.That(row.Age).IsEqualTo("5h");
        await Assert.That(row.Status).IsEqualTo(StatusKind.Failed);
        await Assert.That(row.Badges.Select(b => b.Text)).IsEquivalentTo(
            ["Conflict", "Queue 2nd", "Approved", "3 comments", "Auto-complete"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(row.StateLine).IsEqualTo("Auto-complete set by Noor Sample · Car 2: inspection under way · Merge conflicts · 3 comments");
        await Assert.That(row.Checks.Single()).IsEqualTo(new CheckRow("sample CI", StatusKind.Running, "running · required"));
        await Assert.That(row.Reviewers.Select(r => (r.Name, r.Metadata))).IsEquivalentTo(
            [("Alex Example (you)", "Approved · required"), ("Reviewers", "No vote · group")], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(row.MyVote).IsEqualTo("No vote");
        await Assert.That(row.Badges.Select(b => b.Compact)).IsEquivalentTo(
            ["Conflict", "2nd", "Approved", "3", ""], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(row.Badges[3].IsCommentIcon).IsTrue();
        await Assert.That(row.Badges[3].Tip).IsEqualTo("3 unresolved comments");
        await Assert.That(row.Badges[4].IsAutoCompleteIcon).IsTrue();
        await Assert.That(row.Badges[4].HasCompactText).IsFalse();
        await Assert.That(row.Badges[4].Tip).IsEqualTo("Auto-complete set by Noor Sample");
    }

    [Test]
    public async Task The_state_line_names_the_merge_strategy_auto_complete_will_use()
    {
        var row = new PullRequestRowViewModel(42);
        var pr = Snapshot.Sample() with
        {
            AutoCompleteSetBy = "Noor Sample",
            Completion = new CompletionSettings(PullRequestMergeStrategy.Squash, true, true),
        };

        row.Update(pr, pr.CreatedAt!.Value);

        await Assert.That(row.StateLine).IsEqualTo("Auto-complete set by Noor Sample (Squash commit)");
        await Assert.That(PullRequestPresenter.AutoCompleteLine("Noor Sample", null)).IsEqualTo("Auto-complete set by Noor Sample");
    }

    [Test]
    public async Task A_draft_row_is_neutral_and_says_draft()
    {
        var row = new PullRequestRowViewModel(42);

        row.Update(Snapshot.Sample(mine: true) with { IsDraft = true, ChecksSummary = CheckState.Failed }, DateTimeOffset.UnixEpoch.AddYears(57));

        await Assert.That(row.Status).IsEqualTo(StatusKind.Neutral);
        await Assert.That(row.Badges.Select(b => b.Text)).IsEquivalentTo(["Draft"]);
        await Assert.That(row.ShowsAuthor).IsFalse();
    }

    [Test]
    public async Task The_page_groups_the_fixtures_and_selects_the_first_row()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = new PullRequestsViewModel(fixtures.Connection, test.Services);
        page.OnShown();

        await page.WhenLoadedAsync();

        var panel = page.Panel;
        await Assert.That(panel.NeedsMyReview.Select(r => r.Id)).IsEquivalentTo([4830, 4826, 4833], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(panel.CreatedByMe.Select(r => r.Id)).IsEquivalentTo([4821, 4817, 4809, 4802], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(panel.Other.Select(r => r.Id)).IsEquivalentTo([4824, 4819], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(panel.Detail.Selected!.Id).IsEqualTo(4830);
        await Assert.That(panel.Error).IsNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task J_and_k_move_across_the_groups_and_other_only_when_open()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();

        panel.Detail.MoveSelection(-1);
        await Assert.That(panel.Detail.Selected!.Id).IsEqualTo(4830);
        panel.Detail.MoveSelection(3);
        await Assert.That(panel.Detail.Selected!.Id).IsEqualTo(4821);
        panel.Detail.MoveSelection(10);
        await Assert.That(panel.Detail.Selected!.Id).IsEqualTo(4802);

        panel.ToggleOther();
        panel.Detail.MoveSelection(1);
        await Assert.That(panel.Detail.Selected!.Id).IsEqualTo(4824);

        panel.ToggleOther();
        await Assert.That(panel.Detail.Selected!.Id).IsEqualTo(4830);
    }

    [Test]
    public async Task Actions_that_do_not_apply_are_off_with_a_reason()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;

        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await Assert.That(detail.SetAutoCompleteAction.Command.CanExecute(null)).IsFalse();
        await Assert.That(detail.CancelAutoCompleteAction.Command.CanExecute(null)).IsTrue();

        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4802);
        await Assert.That(detail.AutoCompleteUnavailableReason).IsEqualTo("Votes and auto-complete are off on a draft; publish it first.");

        detail.Selected = panel.NeedsMyReview.Single(r => r.Id == 4830);
        await Assert.That(detail.CanVote).IsTrue();
        await Assert.That(detail.ResetVoteAction.Command.CanExecute(null)).IsFalse();
        await Assert.That(detail.ResetVoteAction.UnavailableReason).IsEqualTo("You have not voted on this pull request.");
        await Assert.That(detail.StartAction("no-such-action")).IsFalse();
    }

    [Test]
    public async Task I_can_vote_on_my_own_pull_request_from_the_page_the_keyboard_and_the_palette()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;

        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);

        await Assert.That(detail.CanVote).IsTrue();
        await Assert.That(detail.ApproveAction.Command.CanExecute(null)).IsTrue();
        await Assert.That(detail.ApproveWithSuggestionsAction.Command.CanExecute(null)).IsTrue();
        await Assert.That(detail.WaitForAuthorAction.Command.CanExecute(null)).IsTrue();
        await Assert.That(detail.RejectAction.Command.CanExecute(null)).IsTrue();
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.A, Avalonia.Input.KeyModifiers.None)).IsEqualTo("approve");

        // The keyboard and the palette start actions by name, as here.
        await Assert.That(detail.StartAction("approve")).IsTrue();
        await Assert.That(test.Services.Actions.Pending!.Consequence).Contains("does not count toward the required reviewers on main");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task On_my_draft_Publish_is_the_action_and_votes_and_auto_complete_wait_for_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;

        await Assert.That(panel.StartAction(PullRequestPanel.SelectDraftAction)).IsTrue();

        await Assert.That(detail.Selected!.Id).IsEqualTo(4802);
        await Assert.That(detail.IsDraft).IsTrue();
        await Assert.That(detail.PublishAction.Command.CanExecute(null)).IsTrue();
        await Assert.That(detail.ApproveAction.Command.CanExecute(null)).IsFalse();
        await Assert.That(detail.SetAutoCompleteAction.Command.CanExecute(null)).IsFalse();
        await Assert.That(detail.ShowMarkAsDraft).IsFalse();
        await Assert.That(detail.AutoCompleteUnavailableReason).IsEqualTo("Votes and auto-complete are off on a draft; publish it first.");

        await Assert.That(detail.StartAction("publish")).IsTrue();
        await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo("Publish !4802?");
        test.Services.Actions.Cancel();

        // Once a refresh says it is published, the draft line goes and Mark as draft comes back.
        detail.Selected!.Update(detail.Selected.Snapshot! with { IsDraft = false }, fixtures.Time.GetUtcNow());

        await Assert.That(detail.IsDraft).IsFalse();
        await Assert.That(detail.AutoCompleteUnavailableReason).IsNull();
        await Assert.That(detail.SetAutoCompleteAction.Command.CanExecute(null)).IsTrue();
        await Assert.That(detail.ShowMarkAsDraft).IsTrue();
        await Assert.That(detail.MarkAsDraftAction.Command.CanExecute(null)).IsTrue();
        await Assert.That(detail.PublishAction.Command.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task Mark_as_draft_is_left_out_on_a_pull_request_I_only_review()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();

        panel.Detail.Selected = panel.NeedsMyReview.Single(r => r.Id == 4830);

        await Assert.That(panel.Detail.ShowMarkAsDraft).IsFalse();
        await Assert.That(panel.Detail.StartAction("mark-draft")).IsFalse();
    }

    [Test]
    public async Task Approve_asks_first_sends_on_confirm_and_refreshes_the_list()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var pipeline = test.Services.Actions;
        var listsBefore = fixtures.Requests.Count(r => r.Contains("searchCriteria.reviewerId", StringComparison.Ordinal));
        var parked = await panel.Lists.ReviewingSource.ParkedAsync();

        await Assert.That(panel.StartAction("approve")).IsTrue();
        await Assert.That((await pipeline.WhenConfirmingAsync()).Title).IsEqualTo("Approve !4830?");
        await Assert.That(fixtures.Bodies).IsEmpty();
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);

        // The refresh after the send: the reviewing list is read again before its loop waits again.
        await panel.Lists.ReviewingSource.ParkedAsync(parked.Number);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("searchCriteria.reviewerId", StringComparison.Ordinal))).IsGreaterThan(listsBefore);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Approved !4830.");
        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo("{\"vote\":10}");
    }

    [Test]
    public async Task Cancel_in_the_dialog_sends_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var pipeline = test.Services.Actions;

        panel.StartAction("reject");
        await Assert.That((await pipeline.WhenConfirmingAsync()).IsDestructive).IsTrue();
        pipeline.Cancel();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Cancelled);

        await Assert.That(fixtures.Bodies).IsEmpty();
        await Assert.That(pipeline.HasResult).IsFalse();
    }

    [Test]
    public async Task Selecting_a_row_with_a_cut_description_loads_the_full_one()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var row = panel.CreatedByMe.Single(r => r.Id == 4821);

        panel.Detail.Selected = row;
        await panel.Detail.DescriptionLoaded;

        await Assert.That(row.Description.Length).IsGreaterThan(row.Snapshot!.Description.Length);
    }

    [Test]
    public async Task The_home_page_shows_needs_my_review_and_created_by_me_with_the_same_detail_pane()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var home = new MyWorkViewModel(test.Services);
        home.OnShown();

        await home.WhenLoadedAsync();

        var panel = home.PullRequests!;
        await Assert.That(panel.ShowOther).IsFalse();
        await Assert.That(panel.NeedsMyReview).Count().IsEqualTo(3);
        await Assert.That(panel.CreatedByMe).Count().IsEqualTo(4);
        await Assert.That(panel.VisibleRows()).Count().IsEqualTo(7);
        await Assert.That(panel.Detail.Selected!.Id).IsEqualTo(4830);
        await Assert.That(home.WorkItems!.Groups).Count().IsEqualTo(3);
        await Assert.That(home.StartAction("approve")).IsTrue();
        await test.Services.Actions.WhenConfirmingAsync();
        test.Services.Actions.Cancel();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }
}
