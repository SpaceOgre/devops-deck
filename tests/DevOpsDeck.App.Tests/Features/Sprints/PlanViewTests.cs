using System.Net;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// The Plan view over the default fixtures: its two sides, what planning changes (and that it sends nothing), the review,
/// the requests and their order, and every way a send can stop. The backlog's stories are 4160, 4166, 4165, 4169 and 4168;
/// Sprint 25 holds 4170 and 4173; Sprint 22, the latest finished one, 4101 and 4131.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PlanViewTests
{
    private const string Org = "https://dev.azure.com/fabrikam-sample";
    private static readonly string _order = $"{Org}/Sample%20Project/Sample%20Project%20Team/_apis/work/workitemsorder?api-version=7.1";

    [Test]
    public async Task It_opens_with_the_backlog_and_the_next_sprint_and_reads_the_finished_one_only_when_chosen()
    {
        await using var page = await Plan.OpenAsync();

        await Assert.That(page.Board.Left.Name).IsEqualTo("Backlog");
        await Assert.That(page.Board.Right.Name).IsEqualTo("Sprint 25");
        await Assert.That(Plan.Stories(page.Board.Left)).IsEquivalentTo([4160, 4166, 4165, 4169, 4168], CollectionOrdering.Matching);
        await Assert.That(Plan.Stories(page.Board.Right)).IsEquivalentTo([4170, 4173], CollectionOrdering.Matching);
        await Assert.That(page.Board.Right.People.Select(p => p.Count).Sum()).IsEqualTo(2);
        await Assert.That(page.Board.Left.People).IsEmpty();
        await Assert.That(page.Page.HasList).IsFalse();
        await Assert.That(page.FinishedReads).IsEqualTo(0);

        // The same place is shown, but off, on the other side.
        await Assert.That(page.Board.Left.Choices.Single(c => c.Place.Name == "Sprint 25").IsEnabled).IsFalse();
        await Assert.That(page.Board.Show(page.Board.Left, "Sprint 25")).IsFalse();

        await Assert.That(page.Board.Show(page.Board.Left, "Sprint 22")).IsTrue();
        await page.Page.WhenLoadedAsync();

        await Assert.That(Plan.Stories(page.Board.Left)).IsEquivalentTo([4101, 4131], CollectionOrdering.Matching);
        await Assert.That(page.FinishedReads).IsEqualTo(1);
    }

    [Test]
    public async Task Planning_sends_nothing_and_counts_the_moves_and_back_again_takes_them_out()
    {
        await using var page = await Plan.OpenAsync();

        page.Tick(4165, 4160);
        page.Board.MoveAcross();

        await Assert.That(Plan.Stories(page.Board.Right)).IsEquivalentTo([4170, 4173, 4160, 4165], CollectionOrdering.Matching);
        await Assert.That(page.Board.BarText).IsEqualTo("2 stories moved, nothing sent yet");
        await Assert.That(page.Page.Views.Tabs[^1].Badge).IsEqualTo("2 not sent");
        await Assert.That(page.Row(4160).Badge).IsEqualTo("new, from the backlog");
        await Assert.That(page.Row(4160).BadgeToolTip).IsNull();
        var counted = page.Board.Left.Rows.Concat(page.Board.Right.Rows).Where(r => r.Badge.EndsWith(" done", StringComparison.Ordinal)).ToList();
        await Assert.That(counted).IsNotEmpty();
        await Assert.That(counted.Where(r => r.BadgeToolTip != r.Item.ProgressToolTip)).IsEmpty();
        await Assert.That(counted[0].BadgeToolTip).Contains("items you cannot see do not");
        await Assert.That(page.Board.Left.Count).IsEqualTo("3 stories, 2 moved out");
        await Assert.That(page.Writes).IsEmpty();
        await Assert.That(page.Page.HasUnsent).IsFalse();

        page.Page.StartAction("view:backlog");
        await Assert.That(page.Page.Views.Tabs[^1].Badge).IsEqualTo("2 not sent");
        await Assert.That(page.Page.Backlog.Groups[0].Rows.Select(r => r.Id)).Contains(4165);
        page.Page.StartAction("view:plan");
        await page.Page.WhenLoadedAsync();

        page.Board.Activate(page.Board.Right);
        page.Tick(4160, 4165);
        page.Board.MoveAcross();

        await Assert.That(page.Board.Draft.IsEmpty).IsTrue();
        await Assert.That(page.Writes).IsEmpty();
    }

    [Test]
    public async Task An_open_story_says_what_comes_along_and_a_task_is_not_ticked()
    {
        await using var page = await Plan.OpenAsync();
        page.Page.StartAction("plan-expand:4160");

        var rows = page.Board.Left.Rows.Where(r => r.IsChild).ToDictionary(r => r.Id, r => r.Note);
        await Assert.That(rows[4161]).IsEqualTo("comes along");
        await Assert.That(rows[4162]).IsEqualTo("stays");
        await Assert.That(rows[4163]).IsEqualTo("comes along");

        page.Board.Tick(page.Row(4161));
        await Assert.That(page.Board.Left.Ticked).IsEmpty();
    }

    [Test]
    public async Task A_ticked_story_the_filter_hides_is_not_moved_and_the_side_says_so()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4168);
        page.Board.Text = "4168";

        await Assert.That(page.Board.Left.TickedText).IsEqualTo("1 ticked · 1 hidden by the filter, not moved");
        page.Board.MoveAcross();

        await Assert.That(page.Board.Draft.Items.Select(i => i.Id)).IsEquivalentTo([4168]);
    }

    [Test]
    public async Task The_finished_sprint_is_a_source_only()
    {
        await using var page = await Plan.OpenAsync();
        page.Board.Show(page.Board.Left, "Sprint 22");
        await page.Page.WhenLoadedAsync();
        var said = new List<string>();
        page.Board.Notice += (_, message) => said.Add(message);

        page.Board.Activate(page.Board.Right);
        page.Select(4170);
        page.Board.MoveAcross();
        await Assert.That(page.Board.Draft.IsEmpty).IsTrue();
        await Assert.That(said.Single()).Contains("Sprint 22 is over");
        await Assert.That(page.Board.DropAt([4170], page.Board.Right, page.Row(4101), lowerHalf: false)).IsNull();

        page.Board.Activate(page.Board.Left);
        page.Select(4101);
        page.Board.MoveAcross();
        await Assert.That(page.Board.Draft.Find(4101)!.Target.Name).IsEqualTo("Sprint 25");
    }

    [Test]
    public async Task Alt_up_in_a_side_is_part_of_the_plan_and_sends_nothing()
    {
        await using var page = await Plan.OpenAsync();
        page.Select(4165);

        await Assert.That(page.Page.MoveRow(BacklogOrder.Top)).IsTrue();
        page.Services.Time.Advance(BacklogBoard.ReorderPause * 2);

        await Assert.That(Plan.Stories(page.Board.Left)[0]).IsEqualTo(4165);
        await Assert.That(page.Board.BarText).IsEqualTo("1 story moved, nothing sent yet");
        await Assert.That(page.Writes).IsEmpty();
    }

    [Test]
    public async Task The_review_shows_every_request_and_Send_sends_them_children_first_then_the_order()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4160);
        page.Board.MoveAcross();
        page.Board.Activate(page.Board.Right);
        page.Select(4160);
        page.Page.MoveRow(BacklogOrder.Top);
        var title = page.Row(4160).Item.Title;

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();

        await Assert.That(page.Actions.Pending!.Title).IsEqualTo("Move 1 story?");
        await Assert.That(page.Writes).IsEmpty();
        var shown = page.Requests();

        await page.ConfirmAsync();
        await review;

        var sent = page.Writes;
        await Assert.That(sent.Select(w => w.Uri).ToList()).IsEquivalentTo(shown.Select(r => r.Uri.AbsoluteUri).ToList(), CollectionOrdering.Matching);
        await Assert.That(sent.Select(w => w.Body).ToList()).IsEquivalentTo(shown.Select(r => r.Body!).ToList(), CollectionOrdering.Matching);
        await Assert.That(sent.Select(w => w.Method)).IsEquivalentTo(["PATCH", "PATCH", "PATCH", "PATCH", "PATCH"]);
        await Assert.That(sent.Take(4).Select(w => IdOf(w.Uri)).ToList()).IsEquivalentTo([4161, 4163, 4164, 4160], CollectionOrdering.Matching);
        await Assert.That(sent[0].Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":1},{"op":"add","path":"/fields/System.IterationPath","value":"Sample Project\\Sprint 25"}]""");
        await Assert.That(sent[4].Uri).Contains("/_apis/work/iterations/5a3c1e00-0000-4000-8000-000000000305/workitemsorder");
        await Assert.That(sent[4].Body).IsEqualTo(
            """{"ids":[4160],"parentId":0,"previousId":0,"nextId":4170,"iterationPath":"Sample Project\\Sprint 25"}""");
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Moved 4160.");
        await Assert.That(page.Board.Draft.IsEmpty).IsTrue();
        await Assert.That(Plan.Stories(page.Board.Right)[0]).IsEqualTo(4160);
        await Assert.That(page.Actions.PendingUndo).IsNull();
        var log = page.Services.ReadLog();
        await Assert.That(log).Contains(PlanSend.ActionName);
        await Assert.That(log).DoesNotContain(title).And.DoesNotContain("Alex Example");
        await Assert.That(page.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Back_to_the_plan_sends_nothing_and_keeps_it()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        page.Actions.CancelCommand.Execute(null);
        await review;

        await Assert.That(page.Writes).IsEmpty();
        await Assert.That(page.Board.Draft.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_second_Enter_sends_nothing_twice()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        var release = page.HoldWrites();

        var review = page.Board.ReviewAsync();
        var second = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var confirmed = page.ConfirmAsync();
        var again = page.ConfirmAsync();
        await page.Board.ReviewAsync();
        release.SetResult();
        await confirmed;
        await again;
        await review;
        await second;

        await Assert.That(page.Writes.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments(4161, HttpStatusCode.Forbidden, "Not moved: 4160, Task 4161: Azure DevOps refused the move (Refused by the test)", 1)]
    [Arguments(4163, HttpStatusCode.PreconditionFailed, "Bug 4163: someone changed it while you planned (4161 was moved first)", 2)]
    [Arguments(4160, HttpStatusCode.InternalServerError, "Not known: 4160, Azure DevOps gave no usable answer", 4)]
    [Arguments(4160, HttpStatusCode.RequestTimeout, "Not known: 4160, Azure DevOps gave no usable answer", 4)]
    public async Task A_failure_inside_a_story_stops_that_story_and_no_other(int fails, HttpStatusCode status, string says, int ofTheStory)
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4160, 4165);
        page.Board.MoveAcross();
        page.Fixtures.Capture.Status = (method, uri) => method == "PATCH" && uri.Contains($"/workitems/{fails}?", StringComparison.Ordinal) ? status : null;

        await page.SendAsync();

        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        var message = page.Actions.LastResult!.Message;
        await Assert.That(message).Contains(says);
        await Assert.That(message).Contains("Moved 4165.");
        await Assert.That(message).Contains("It is still in your plan.");
        await Assert.That(page.Board.Draft.Items.Select(i => i.Id)).IsEquivalentTo([4160]);
        await Assert.That(page.Writes.Count(w => IdOf(w.Uri) is >= 4160 and <= 4164)).IsEqualTo(ofTheStory);
    }

    [Test]
    public async Task A_story_moved_but_not_placed_says_so_and_stays_to_be_placed()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        page.Board.Activate(page.Board.Right);
        page.Select(4165);
        page.Page.MoveRow(BacklogOrder.Top);
        page.Fixtures.Capture.Status = (method, uri) => method == "PATCH" && uri.Contains("workitemsorder", StringComparison.Ordinal)
            ? HttpStatusCode.Forbidden
            : null;

        await page.SendAsync();

        await Assert.That(page.Actions.LastResult!.Message).Contains("4165 was moved but not placed: Azure DevOps refused the new place (Refused by the test).");
        var left = page.Board.Draft.Items.Single();
        await Assert.That(left.IsMove).IsFalse();
        await Assert.That(left.IsPlaced).IsTrue();
    }

    [Test]
    public async Task A_story_taken_out_of_the_plan_while_it_is_sent_is_not_sent()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4169);
        page.Board.MoveAcross();
        var release = new TaskCompletionSource();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("/_apis/wit/workitems/", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            reached.TrySetResult();
            return release.Task;
        };

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var confirmed = page.ConfirmAsync();
        await reached.Task.WaitAsync(Wait.Limit);
        page.Board.Draft.Remove(4169);
        release.SetResult();
        await confirmed;
        await review;

        await Assert.That(page.Writes.Select(w => IdOf(w.Uri))).IsEquivalentTo([4165]);
        await Assert.That(page.Actions.LastResult!.Message).Contains("Moved 4165.").And.Contains("Not moved: 4169, you changed it in the plan");
    }

    [Test]
    public async Task Cancelling_half_way_reports_what_was_sent_and_keeps_the_rest()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4169);
        page.Board.MoveAcross();
        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var list = page.Board.Lists!.Value!;
        var built = PlanSend.Build(list, page.Board.Places, page.Board.Draft);
        page.Actions.CancelCommand.Execute(null);
        await review;
        using var cancel = new CancellationTokenSource();

        var (message, all) = await PlanSend.SendAsync(
            page.Services.Services.Connection.Primary!,
            built,
            page.Board.Draft,
            () => true,
            _ => Task.FromResult(list),
            _ => cancel.Cancel(),
            _ => { },
            _ => { },
            cancel.Token);

        await Assert.That(all).IsFalse();
        await Assert.That(message).Contains("Moved 4165.").And.Contains("Not moved: 4169, sending was cancelled.");
        await Assert.That(page.Writes.Select(w => IdOf(w.Uri))).IsEquivalentTo([4165]);
        await Assert.That(page.Board.Draft.Items.Select(i => i.Id)).IsEquivalentTo([4169]);
    }

    [Test]
    public async Task A_refresh_keeps_the_plan_and_marks_what_changed_under_it()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4168, 4169);
        page.Board.MoveAcross();

        // 4165 moved by someone else, 4168 gone.
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("workitemsbatch", StringComparison.Ordinal) ? MoveInBatch(text, 4165, "Sample Project\\\\Sprint 24")
            : uri.Contains("top=401", StringComparison.Ordinal) ? WithoutInWiql(text, 4168)
            : text;
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);

        await Assert.That(page.Board.Draft.Count).IsEqualTo(3);
        await Assert.That(page.Row(4165).Mark).Contains("moved by someone else to Sprint 24");
        await Assert.That(page.Row(4168).Mark).Contains("closed, removed or moved away");

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var shown = page.Requests();
        await Assert.That(shown.Select(r => IdOf(r.Uri.AbsoluteUri))).IsEquivalentTo([4169]);
        await page.ConfirmAsync();
        await review;

        await Assert.That(page.Board.Draft.Items.Select(i => i.Id)).IsEquivalentTo([4165, 4168]);
        await Assert.That(page.Actions.LastResult!.Message).Contains("Not sent: User Story 4165").And.Contains("Not sent: User Story 4168");
    }

    [Test]
    public async Task S_on_a_planned_story_in_the_backlog_view_asks_which_counts()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        page.Page.StartAction("view:backlog");
        await page.Page.WhenLoadedAsync();
        page.Page.Backlog.Detail.Selection.SelectRow(page.Page.Backlog.VisibleRows().Single(r => r.Id == 4165));
        var detail = page.Page.Backlog.Detail;

        detail.StartMove(detail.NextSprintTarget!);
        await page.Actions.WhenConfirmingAsync().WaitAsync(Wait.Limit);

        await Assert.That(page.Actions.Pending!.Title).IsEqualTo("User Story 4165 is in your plan. Which counts?");
        await Assert.That(page.Actions.Pending.Connection!.Project).IsEqualTo("Sample Project");
        await Assert.That(page.Writes).IsEmpty();
        page.Actions.CancelCommand.Execute(null);
        await detail.Moving;
        await Assert.That(page.Writes).IsEmpty();
        await Assert.That(page.Board.Draft.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Move_now_instead_is_an_answer_and_reports_only_the_move()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        page.Page.StartAction("view:backlog");
        await page.Page.WhenLoadedAsync();
        page.Page.Backlog.Detail.Selection.SelectRow(page.Page.Backlog.VisibleRows().Single(r => r.Id == 4165));
        var detail = page.Page.Backlog.Detail;
        var said = new List<string>();
        page.Actions.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(page.Actions.LastResult) && page.Actions.LastResult is { } result)
            {
                said.Add(result.Message);
            }
        };

        detail.StartMove(detail.NextSprintTarget!);
        await page.Actions.WhenConfirmingAsync().WaitAsync(Wait.Limit);
        page.Actions.Confirm();
        await detail.Moving;
        await page.Actions.LastRun;

        await Assert.That(said).HasSingleItem();
        await Assert.That(said[0]).StartsWith("Moved User Story 4165 from the backlog to ");
    }

    [Test]
    public async Task Discarding_more_than_one_move_asks_first()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        await page.Board.DiscardAsync();
        await Assert.That(page.Board.Draft.IsEmpty).IsTrue();

        page.Tick(4165, 4168);
        page.Board.MoveAcross();
        var discard = page.Board.DiscardAsync();
        await Assert.That(page.Actions.Pending!.Title).IsEqualTo("Discard the plan?");
        await Assert.That(page.Board.Draft.Count).IsEqualTo(2);
        await page.ConfirmAsync();
        await discard;

        await Assert.That(page.Board.Draft.IsEmpty).IsTrue();
        await Assert.That(page.Writes).IsEmpty();
    }

    [Test]
    public async Task The_plan_stays_over_the_views_and_a_page_made_again()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        page.Page.OnHidden();
        page.Page.Dispose();

        using var other = await BacklogViewTests.OpenAsync(page.Services);
        await Assert.That(other.IsPlanView).IsTrue();
        await Assert.That(other.Plan.Draft.Count).IsEqualTo(1);
        await Assert.That(page.Services.Services.Drafts.OfType<PlanStore>().Count()).IsEqualTo(1);
    }

    [Test]
    public async Task A_plan_of_another_project_or_team_is_not_this_connections()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        var store = page.Services.Services.Drafts.OfType<PlanStore>().Single();
        var current = page.Services.Services.Connection.Primary!;

        await Assert.That(store.BelongsTo(current.Organization.BaseUri, current.ProjectId, current.TeamId)).IsTrue();
        await Assert.That(store.BelongsTo(current.Organization.BaseUri, Guid.NewGuid(), current.TeamId)).IsFalse();
        await Assert.That(store.BelongsTo(current.Organization.BaseUri, current.ProjectId, Guid.NewGuid())).IsFalse();
        await Assert.That(store.PlannedFor(current, 4165)).IsEqualTo("moving to Sprint 25");
        await Assert.That(store.PlannedFor(current, 4166)).IsNull();
        await Assert.That(store.Unsent).IsEqualTo("1 story moved, nothing sent yet");
    }

    [Test]
    public async Task The_review_reads_once_and_sends_one_request_per_item_and_one_per_placed_story()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4166, 4169);
        page.Board.MoveAcross();
        var before = page.Fixtures.Requests.Count;

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var reads = page.Fixtures.Requests.Skip(before).ToList();
        await page.ConfirmAsync();
        await review;

        // Stories and children: a WIQL each and their batches; no request per story.
        await Assert.That(reads.Count(r => r.Contains("/_apis/wit/wiql", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(reads.Count).IsEqualTo(9);
        // Three stories and one open task, and nothing to order.
        await Assert.That(page.Writes.Count).IsEqualTo(4);
    }

    [Test]
    public async Task A_story_moved_in_is_shown_at_its_backlog_rank_and_placing_it_last_is_sent()
    {
        await using var page = await Plan.OpenAsync();
        page.Board.Activate(page.Board.Right);
        page.Move(4170);
        await Assert.That(Plan.Stories(page.Board.Left)[0]).IsEqualTo(4170);

        page.Board.Activate(page.Board.Left);
        page.Select(4170);
        page.Page.MoveRow(BacklogOrder.Bottom);

        await Assert.That(page.Board.Draft.Find(4170)!.IsPlaced).IsTrue();
        await page.SendAsync();
        await Assert.That(page.Writes[^1].Body).Contains("\"previousId\":4168");
    }

    [Test]
    public async Task A_story_put_back_between_its_neighbours_leaves_the_draft_also_when_others_are_planned()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4160);
        page.Board.Activate(page.Board.Left);
        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Board.Draft.Count).IsEqualTo(2);

        page.Page.MoveRow(BacklogOrder.Down);

        await Assert.That(page.Board.Draft.Items.Select(i => i.Id)).IsEquivalentTo([4160]);
    }

    [Test]
    public async Task After_S_the_row_next_to_it_is_selected()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);

        await Assert.That(page.Board.Selected!.Id).IsEqualTo(4169);
    }

    [Test]
    public async Task The_review_names_every_child_where_it_is_and_what_stays()
    {
        await using var page = await Plan.OpenAsync();
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("workitemsbatch", StringComparison.Ordinal) ? MoveInBatch(text, 4161, "Sample Project\\Sprint 24") : text;
        page.Move(4160);

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var line = ((PlanReviewForm)page.Actions.PendingForm!).Groups.Single().Lines.Single();

        await Assert.That(line.Children.Count).IsEqualTo(3);
        await Assert.That(line.Children[0]).IsEqualTo("with 4161 Reminder schedule settings per customer · now in Sprint 24");
        await Assert.That(line.Notes[0]).IsEqualTo("1 closed task or bug stays in the backlog.");
        await Assert.That(line.Notes[^1]).Contains("The app does not know whether Task 4164 (Blocked) is closed");
        page.Actions.CancelCommand.Execute(null);
        await review;
    }

    [Test]
    public async Task A_story_that_is_there_already_leaves_the_plan_in_neutral_words()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4169);
        page.Board.MoveAcross();
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("workitemsbatch", StringComparison.Ordinal) ? MoveInBatch(text, 4165, "Sample Project\\Sprint 25") : text;

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var form = (PlanReviewForm)page.Actions.PendingForm!;

        await Assert.That(form.TakenOut.Single()).Contains("already in Sprint 25");
        await Assert.That(form.LeftOut).IsEmpty();
        await Assert.That(page.Board.Draft.Items.Select(i => i.Id)).IsEquivalentTo([4169]);
        await page.ConfirmAsync();
        await review;
        await Assert.That(page.Actions.LastResult!.Message).DoesNotContain("still in your plan");
    }

    [Test]
    public async Task A_renamed_target_sprint_is_sent_to_as_it_is_now()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("/teamsettings/iterations", StringComparison.Ordinal) ? text.Replace("Sprint 25", "Sprint 25b", StringComparison.Ordinal) : text;

        await page.SendAsync();

        await Assert.That(page.Writes.Single().Body).Contains("Sprint 25b");
    }

    [Test]
    public async Task A_story_whose_target_sprint_left_the_list_stays_on_its_side_with_the_mark()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("/teamsettings/iterations?", StringComparison.Ordinal) ? WithoutIteration(text, "Sprint 25") : text;

        // F5: a poll uses the sprints read in the last minutes.
        TeamReads.For(page.Board.Lists!.Connection, page.Services.Services.Time).Outdate();
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);

        await Assert.That(Plan.Stories(page.Board.Left)).Contains(4165);
        await Assert.That(page.Row(4165).Mark).IsNotNull();
    }

    [Test]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.NonAuthoritativeInformation)]
    public async Task An_answer_that_holds_for_every_request_stops_the_send(HttpStatusCode status)
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4169);
        page.Board.MoveAcross();
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? status : null;

        await page.SendAsync();

        // One item tried (a 429 is retried by the client itself), and nothing after it.
        await Assert.That(page.Writes.Select(w => IdOf(w.Uri)).Distinct()).IsEquivalentTo([4165]);
        var message = page.Actions.LastResult!.Message;
        await Assert.That(message).Contains("Sending stopped:").And.Contains("Not sent: 4165 and 4169.");
        await Assert.That(message).DoesNotContain("someone changed it");
        await Assert.That(page.Board.Draft.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_send_whose_project_check_is_refused_says_so_and_not_that_azure_devops_refused_the_move()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        // The client's check is the batch that asks for the project alone; the send's own re-read asks for more.
        page.Fixtures.Capture.Status = (_, uri) => uri.Contains("workitemsbatch", StringComparison.Ordinal)
            && page.Fixtures.Capture.Bodies[^1].Body.Contains("\"fields\":[\"System.TeamProject\"]", StringComparison.Ordinal)
                ? HttpStatusCode.NotFound
                : null;

        await page.SendAsync();

        var message = page.Actions.LastResult!.Message;
        await Assert.That(message).Contains("Nothing was sent: could not check which project work item 4165 is in.");
        await Assert.That(message).DoesNotContain("refused the move").And.DoesNotContain("someone changed it");
        await Assert.That(page.Writes).IsEmpty();
    }

    [Test]
    public async Task A_refusal_of_an_item_that_has_another_revision_says_it_was_changed()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        var sent = false;
        page.Fixtures.Capture.Status = (method, _) =>
        {
            sent |= method == "PATCH";
            return method == "PATCH" ? HttpStatusCode.BadRequest : null;
        };
        page.Fixtures.Capture.MapBody = (uri, text) =>
            sent && uri.Contains("workitemsbatch", StringComparison.Ordinal) ? text.Replace("\"rev\"", "\"rev\":99,\"was\"", StringComparison.Ordinal) : text;

        await page.SendAsync();

        await Assert.That(page.Actions.LastResult!.Message).Contains("Not moved: 4165, someone changed it while you planned.");
    }

    [Test]
    public async Task A_failure_of_any_kind_still_gives_the_report_and_cleans_the_draft()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4169);
        page.Board.MoveAcross();
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("/workitems/4165?", StringComparison.Ordinal) ? throw new InvalidOperationException("Anything.") : text;

        await page.SendAsync();

        await Assert.That(page.Actions.LastResult!.Message).Contains("Moved 4169.").And.Contains("Not known: 4165, Azure DevOps gave no usable answer");
        await Assert.That(page.Board.Draft.Items.Select(i => i.Id)).IsEquivalentTo([4165]);
    }

    [Test]
    public async Task No_order_is_sent_next_to_a_story_whose_order_failed()
    {
        await using var page = await Plan.OpenAsync();
        page.Board.Activate(page.Board.Left);
        page.Select(4169);
        page.Page.MoveRow(BacklogOrder.Top);
        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Top);
        var orders = 0;
        page.Fixtures.Capture.Status = (method, uri) =>
            method == "PATCH" && uri.Contains("workitemsorder", StringComparison.Ordinal) && orders++ == 0 ? HttpStatusCode.Forbidden : null;

        await page.SendAsync();

        await Assert.That(page.Writes.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Message).Contains("it was to be placed next to");
        await Assert.That(page.Board.Draft.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_list_that_cannot_be_read_before_ordering_is_said_once_and_not_as_a_refusal()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4169);
        page.Board.MoveAcross();
        page.Board.Activate(page.Board.Right);
        page.Select(4169);
        page.Page.MoveRow(BacklogOrder.Top);
        page.Select(4165);
        page.Page.MoveRow(BacklogOrder.Top);
        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var sent = false;
        page.Fixtures.Capture.Status = (method, uri) =>
        {
            sent |= method == "PATCH";
            return sent && uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        };

        await page.ConfirmAsync();
        await review;

        var message = page.Actions.LastResult!.Message;
        await Assert.That(message).Contains("moved but not placed: the list could not be read.");
        await Assert.That(message.Split("the list could not be read").Length).IsEqualTo(2);
        await Assert.That(message).DoesNotContain("refused");
    }

    [Test]
    public async Task A_finished_sprint_that_cannot_be_read_is_not_asked_for_again_at_every_key()
    {
        await using var page = await Plan.OpenAsync();
        page.Fixtures.Capture.Status = (_, uri) => uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        var finished = page.Board.Places.Single(p => p.IsFinished);

        _ = page.Page.StartAction($"plan-left:{finished.Name}");
        await page.Board.WhenLoadedAsync();
        page.Board.Activate(page.Board.Right);
        page.Board.Activate(page.Board.Left);
        page.Board.Tick(page.Board.Right.Rows[0]);
        await page.Board.WhenLoadedAsync();

        await Assert.That(page.FinishedReads).IsEqualTo(1);
    }

    [Test]
    public async Task The_finished_sprint_stories_go_in_at_their_rank_and_a_requirement_level_item_under_a_story_is_listed()
    {
        var backlog = new TeamBacklog(["User Story", "Bug"], ["Task"], null, "Orchard", null, []);
        BacklogList List(IReadOnlyList<WorkItemSnapshot> stories, IReadOnlyList<WorkItemSnapshot> children) =>
            new([], backlog, stories, children, []);
        WorkItemSnapshot Item(int id, string type, double rank, int? parent = null) =>
            new(id, 1, type, $"{type} {id}", "New", null, null, "Orchard", parent, null, string.Empty, false, Order: rank);

        var merged = PlanRules.Merge(
            List([Item(1, "User Story", 10), Item(3, "User Story", 30)], [Item(2, "Bug", 20, parent: 1)]),
            List([Item(2, "Bug", 20, parent: 1)], []));

        await Assert.That(merged.Stories.Select(s => s.Id)).IsEquivalentTo([1, 2, 3], CollectionOrdering.Matching);
        await Assert.That(merged.Children).IsEmpty();
    }

    [Test]
    public async Task After_a_failed_order_the_order_shown_and_sent_next_is_the_same()
    {
        await using var page = await Plan.OpenAsync();
        page.Board.Activate(page.Board.Left);
        page.Select(4169);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Page.MoveRow(BacklogOrder.Up);
        var shown = Plan.Stories(page.Board.Left);
        var orders = 0;
        page.Fixtures.Capture.Status = (method, uri) =>
            method == "PATCH" && uri.Contains("workitemsorder", StringComparison.Ordinal) && orders++ == 1 ? HttpStatusCode.Forbidden : null;

        await page.SendAsync();

        await Assert.That(page.Board.Draft.Count).IsEqualTo(1);
        await Assert.That(Plan.Stories(page.Board.Left)).IsEquivalentTo(shown, CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_requirement_level_item_under_a_story_is_said_not_to_move_with_it()
    {
        await using var page = await Plan.OpenAsync();
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("workitemsbatch", StringComparison.Ordinal) ? WithParent(text, 4168, 4160) : text;
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        page.Move(4160);

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var line = ((PlanReviewForm)page.Actions.PendingForm!).Groups.Single().Lines.Single();
        await Assert.That(string.Join(" ", line.Notes)).Contains("Not moved with it: User Story 4168");
        await page.ConfirmAsync();
        await review;

        await Assert.That(page.Writes.Select(w => IdOf(w.Uri))).IsEquivalentTo([4161, 4163, 4164, 4160]);
    }

    [Test]
    public async Task No_answer_stops_the_send_and_says_what_is_not_known()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4169);
        page.Board.MoveAcross();
        page.Fixtures.Capture.NoAnswer = (method, _) => method == "PATCH";

        await page.SendAsync();

        await Assert.That(page.Writes.Select(w => IdOf(w.Uri)).Distinct()).IsEquivalentTo([4165]);
        var message = page.Actions.LastResult!.Message;
        await Assert.That(message).Contains("Not known: 4165, Azure DevOps did not answer").And.Contains("Not sent: 4169.");
        await Assert.That(message).DoesNotContain("Not moved: 4165");
        await Assert.That(page.Board.Draft.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Nothing_to_send_says_why_a_placed_story_cannot_be_placed()
    {
        await using var page = await Plan.OpenAsync();
        page.Board.Activate(page.Board.Left);
        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Top);
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("backlogconfiguration", StringComparison.Ordinal) ? text.Replace("Microsoft.VSTS.Common.StackRank", "no order", StringComparison.Ordinal) : text;

        await page.Board.ReviewAsync();

        await Assert.That(page.Actions.LastResult!.Message).Contains("Nothing to send.").And.Contains("4168: not placed, ");
    }

    [Test]
    public async Task A_change_of_order_in_a_sprint_that_finished_meanwhile_is_not_sent()
    {
        var sprint = new PlanPlace("24", "Sprint 24", @"Orchard\Sprint 24", Guid.NewGuid());
        var list = new BacklogList([], new TeamBacklog(["User Story"], ["Task"], null, "Orchard", null, []), [], [], []);
        var item = new PlanItem(new PlanStory(1, "User Story", "An invented story", sprint.Path, sprint), sprint, IsPlaced: true);
        var story = new WorkItemSnapshot(1, 1, "User Story", "An invented story", "New", null, null, sprint.Path, null, null, string.Empty, false);

        await Assert.That(PlanRules.Check(list, [sprint], item, story)).IsEqualTo(PlanIssue.None);
        await Assert.That(PlanRules.Check(list, [sprint with { IsFinished = true }], item, story)).IsEqualTo(PlanIssue.TargetClosed);
    }

    [Test]
    public async Task The_order_takes_the_parent_as_it_is_when_it_is_sent()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        page.Board.Activate(page.Board.Right);
        page.Select(4165);
        page.Page.MoveRow(BacklogOrder.Top);
        var sent = false;
        page.Fixtures.Capture.Status = (method, _) =>
        {
            sent |= method == "PATCH";
            return null;
        };

        // Someone gives it another parent once the send has started.
        page.Fixtures.Capture.MapBody = (uri, text) =>
            sent && uri.Contains("workitemsbatch", StringComparison.Ordinal) ? WithParent(text, 4165, 4150) : text;

        await page.SendAsync();

        await Assert.That(page.Writes[^1].Body).Contains("\"ids\":[4165],\"parentId\":4150,");
    }

    [Test]
    [Arguments("Other Project", "This work item is in Other Project.")]
    [Arguments(null, "Azure DevOps did not say which project it is in.")]
    public async Task An_order_of_a_story_that_is_not_known_to_be_in_this_project_is_not_sent(string? project, string said)
    {
        await using var page = await Plan.OpenAsync();
        page.Board.Activate(page.Board.Left);
        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Top);
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("workitemsbatch", StringComparison.Ordinal) ? OtherProjectTests.WithProject(text, 4168, project) : text;

        await page.SendAsync();

        await Assert.That(page.Writes).IsEmpty();
        await Assert.That(page.Actions.LastResult!.Message).Contains("4168 was not placed: " + said);
        await Assert.That(page.Board.Draft.Count).IsEqualTo(1);
    }

    [Test]
    public async Task An_order_whose_neighbours_changed_places_is_not_sent()
    {
        await using var page = await Plan.OpenAsync();
        page.Board.Activate(page.Board.Left);
        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Page.MoveRow(BacklogOrder.Up);
        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();

        // The read after the one Send makes: someone reordered 4166 and 4165 in between.
        var reads = 0;
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("top=401", StringComparison.Ordinal) && ++reads == 2 ? SwappedInWiql(text, 4166, 4165) : text;
        await page.ConfirmAsync();
        await review;

        await Assert.That(page.Writes).IsEmpty();
        await Assert.That(page.Actions.LastResult!.Message).Contains("4168 was not placed: the stories it was placed between have changed places.");
        await Assert.That(page.Board.Draft.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Enter_does_not_send_a_plan()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();

        await Assert.That(page.Actions.PendingConfirmsOnEnter).IsFalse();
        page.Actions.CancelCommand.Execute(null);
        await review;
    }

    [Test]
    public async Task The_last_report_stays_on_the_bar_until_it_is_dismissed()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        await page.SendAsync();

        // The next action replaces the notice.
        page.Actions.ReportFailure("Something else.");

        await Assert.That(page.Board.Report).IsEqualTo("Moved 4165.");
        page.Page.OnHidden();
        page.Page.Dispose();
        using var other = await BacklogViewTests.OpenAsync(page.Services);
        await Assert.That(other.Plan.Report).IsEqualTo("Moved 4165.");
        other.Plan.DismissReport();
        await Assert.That(other.Plan.Report).IsNull();
    }

    [Test]
    public async Task A_change_after_the_review_sends_nothing_and_shows_the_review_again_with_the_change_marked()
    {
        await using var page = await Plan.OpenAsync();
        page.Tick(4165, 4169);
        page.Board.MoveAcross();
        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var first = (PlanReviewForm)page.Actions.PendingForm!;

        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("workitemsbatch", StringComparison.Ordinal) ? WithRevision(text, 4165, 7) : text;
        var again = page.Actions.WhenConfirmingAsync();
        await page.ConfirmAsync();
        await again.WaitAsync(Wait.Limit);

        await Assert.That(page.Writes).IsEmpty();
        var second = (PlanReviewForm)page.Actions.PendingForm!;
        await Assert.That(second).IsNotSameReferenceAs(first);
        await Assert.That(second.Warning).Contains("nothing was sent");
        var lines = second.Groups.Single().Lines;
        await Assert.That(lines.Single(l => l.Title.StartsWith("4165 ", StringComparison.Ordinal)).Mark).IsEqualTo("Edited in Azure DevOps since you looked");
        await Assert.That(lines.Single(l => l.Title.StartsWith("4169 ", StringComparison.Ordinal)).Mark).IsNull();

        await page.ConfirmAsync();
        await review;

        await Assert.That(page.Writes.Count).IsEqualTo(2);
        await Assert.That(page.Writes[0].Body).Contains("\"value\":7}");
        await Assert.That(page.Board.Draft.IsEmpty).IsTrue();
    }

    [Test]
    public async Task A_task_added_between_review_and_send_sends_nothing_and_is_in_the_next_review()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4160);

        // 4163 is not under the story yet when the review reads.
        page.Fixtures.Capture.MapBody = (uri, text) => uri.Contains("top=1001", StringComparison.Ordinal) ? WithoutInWiql(text, 4163) : text;
        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        page.Fixtures.Capture.MapBody = null;

        var again = page.Actions.WhenConfirmingAsync();
        await page.ConfirmAsync();
        await again.WaitAsync(Wait.Limit);

        await Assert.That(page.Writes).IsEmpty();
        var line = ((PlanReviewForm)page.Actions.PendingForm!).Groups.Single().Lines.Single();
        await Assert.That(line.Mark).IsEqualTo("Changed since you looked");

        await page.ConfirmAsync();
        await review;
        await Assert.That(page.Writes.Select(w => IdOf(w.Uri))).IsEquivalentTo([4161, 4163, 4164, 4160]);
    }

    [Test]
    public async Task The_bar_says_how_far_a_send_has_come()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        var release = new TaskCompletionSource();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("/_apis/wit/workitems/", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            reached.TrySetResult();
            return release.Task;
        };
        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();
        var confirmed = page.ConfirmAsync();
        await reached.Task.WaitAsync(Wait.Limit);

        await Assert.That(page.Board.BarText).IsEqualTo("Sending the plan: 1 of 1…");

        release.SetResult();
        await confirmed;
        await review;
        await Assert.That(page.Board.BarText).StartsWith("Nothing planned");
    }

    [Test]
    public async Task The_review_reads_the_tasks_and_bugs_of_the_moved_stories_only()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        var before = page.Fixtures.Capture.Bodies.Count;

        var review = page.Board.ReviewAsync();
        await page.Board.WhenLoadedAsync();

        var queries = page.Fixtures.Capture.Bodies.Skip(before).Where(b => b.Body.Contains("[System.Parent]", StringComparison.Ordinal)).ToList();
        await Assert.That(queries.Single().Body).Contains("[System.Parent] = 4165 ");
        page.Actions.CancelCommand.Execute(null);
        await review;
    }

    [Test]
    public async Task A_list_with_more_tasks_than_it_reads_says_so_while_planning()
    {
        await using var page = await Plan.OpenAsync();
        await Assert.That(page.Board.Warning).IsNull();
        var many = string.Join(',', Enumerable.Repeat("{\"id\":4161}", LoadBacklog.MaxChildren + 1));
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("top=1001", StringComparison.Ordinal) ? $"{{\"workItems\":[{many}]}}" : text;

        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);

        await Assert.That(page.Board.Warning).Contains("Not every task and bug is read here");
    }

    [Test]
    public async Task A_story_the_review_said_would_not_be_placed_is_not_a_failure()
    {
        await using var page = await Plan.OpenAsync();
        page.Move(4165);
        page.Board.Activate(page.Board.Right);
        page.Select(4165);
        page.Page.MoveRow(BacklogOrder.Top);
        page.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("backlogconfiguration", StringComparison.Ordinal) ? text.Replace("Microsoft.VSTS.Common.StackRank", "no order", StringComparison.Ordinal) : text;

        await page.SendAsync();

        await Assert.That(page.Actions.LastResult!.Message).Contains("4165 was moved but not placed: the team's backlog has no order field.");
        await Assert.That(page.Actions.LastResult!.Succeeded).IsTrue();
    }

    private static string SwappedInWiql(string text, int first, int second)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        var items = node["workItems"]!.AsArray();
        foreach (var item in items)
        {
            var id = (int)item!["id"]!;
            if (id == first || id == second)
            {
                item["id"] = id == first ? second : first;
            }
        }

        return node.ToJsonString();
    }

    private static string WithRevision(string text, int id, int rev)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        foreach (var item in node["value"]!.AsArray().Where(i => (int)i!["id"]! == id))
        {
            item!["rev"] = rev;
        }

        return node.ToJsonString();
    }

    private static string WithParent(string text, int id, int parent)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        foreach (var item in node["value"]!.AsArray().Where(i => (int)i!["id"]! == id))
        {
            item!["fields"]!["System.Parent"] = parent;
        }

        return node.ToJsonString();
    }

    private static string WithoutIteration(string text, string name)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        var values = node["value"]!.AsArray();
        values.Remove(values.FirstOrDefault(i => (string?)i!["name"] == name));
        return node.ToJsonString();
    }

    private static int IdOf(string uri)
    {
        var at = uri.IndexOf("/workitems/", StringComparison.Ordinal) + "/workitems/".Length;
        return int.Parse(uri[at..uri.IndexOf('?', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string WithoutInWiql(string text, int id)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        var items = node["workItems"]!.AsArray();
        items.Remove(items.FirstOrDefault(i => (int)i!["id"]! == id));
        return node.ToJsonString();
    }

    private static string MoveInBatch(string text, int id, string path)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        foreach (var item in node["value"]!.AsArray())
        {
            if ((int)item!["id"]! == id)
            {
                item["fields"]!["System.IterationPath"] = path.Replace(@"\\", @"\", StringComparison.Ordinal);
            }
        }

        return node.ToJsonString();
    }

    // The page on the Plan view.
    internal sealed class Plan : IAsyncDisposable
    {
        public required DefaultFixtures Fixtures { get; init; }

        public required TestServices Services { get; init; }

        public required SprintsViewModel Page { get; init; }

        public PlanBoard Board => Page.Plan;

        public ActionPipeline Actions => Services.Services.Actions;

        public List<(string Method, string Uri, string Body)> Writes => [.. Fixtures.Bodies];

        public int FinishedReads => Fixtures.Capture.Bodies.Count(b => b.Body.Contains("[System.IterationPath] = ", StringComparison.Ordinal));

        public static async Task<Plan> OpenAsync()
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            var page = await BacklogViewTests.OpenAsync(test);
            _ = page.StartAction("view:plan");
            await page.WhenLoadedAsync();
            return new Plan { Fixtures = fixtures, Services = test, Page = page };
        }

        public PlanRow Row(int id) => Board.Left.Rows.Concat(Board.Right.Rows).Single(r => r.Id == id);

        public static List<int> Stories(PlanSide side) => [.. side.Rows.Where(r => !r.IsChild).Select(r => r.Id)];

        public void Select(int id)
        {
            var row = Row(id);
            Board.SideOf(row)!.Selection.SelectRow(row);
        }

        public void Tick(params int[] ids)
        {
            foreach (var id in ids)
            {
                Board.Tick(Row(id));
            }
        }

        public void Move(int id)
        {
            Select(id);
            Board.Activate(Board.SideOf(Row(id))!);
            Board.MoveAcross();
        }

        public IReadOnlyList<WriteRequest> Requests() => ((PlanReviewForm)Actions.PendingForm!).Requests;

        public Task<ActionOutcome> ConfirmAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            return Actions.LastRun;
        }

        public async Task SendAsync()
        {
            var review = Board.ReviewAsync();
            await Board.WhenLoadedAsync();
            await ConfirmAsync();
            await review;
        }

        public TaskCompletionSource HoldWrites()
        {
            var release = new TaskCompletionSource();
            Fixtures.Capture.Hold = uri => uri.Contains("/_apis/wit/workitems/", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
            return release;
        }

        public ValueTask DisposeAsync()
        {
            Fixtures.Capture.Hold = null;
            Page.Dispose();
            Services.Dispose();
            Fixtures.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
