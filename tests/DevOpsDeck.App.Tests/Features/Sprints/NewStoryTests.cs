using System.Net;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Tests.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// New user story from the Backlog view over the default fixtures: what the form offers, the exact requests, the check
/// that must pass, a placing that fails after the create, no second create, what is kept when it is closed, the request
/// counts and the log.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class NewStoryTests
{
    private const string CreateUri = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/wit/workitems/$User%20Story";
    private const string ReorderUri = "https://dev.azure.com/fabrikam-sample/Sample%20Project/Sample%20Project%20Team/_apis/work/workitemsorder?api-version=7.1";
    private const string Area = """{"op":"add","path":"/fields/System.AreaPath","value":"Sample Project\\Web"}""";
    private const string Backlog = """{"op":"add","path":"/fields/System.IterationPath","value":"Sample Project"}""";

    [Test]
    public async Task The_form_offers_the_backlog_and_the_sprints_the_parents_and_the_people_the_page_knows()
    {
        await using var story = await Story.OpenAsync();
        var form = story.Form;

        await Assert.That(story.Pending.Title).IsEqualTo("New user story");
        await Assert.That(form.Wheres.Select(w => w.Display)).IsEquivalentTo(
            ["Backlog", "Sprint 23", "Sprint 24", "Sprint 25"], CollectionOrdering.Matching);
        await Assert.That(form.Where!.IsBacklog).IsTrue();
        await Assert.That(form.PlaceChoice!.Name).IsEqualTo("Top of the backlog");
        await Assert.That(form.Parents.All.Select(p => p.ToString())).IsEquivalentTo(
            ["None", "Feature 4090 · Billing revamp"], CollectionOrdering.Matching);
        await Assert.That(form.People.Select(p => p.Name).Take(2)).IsEquivalentTo(["Nobody", "Me"], CollectionOrdering.Matching);
        await Assert.That(form.People.Count).IsGreaterThan(2);
        await Assert.That(form.People.Select(p => p.UniqueName).Distinct(StringComparer.OrdinalIgnoreCase).Count()).IsEqualTo(form.People.Count);
        await Assert.That(form.Assignee!.Name).IsEqualTo("Nobody");
        await Assert.That(form.HasAcceptanceCriteria).IsTrue();
        await Assert.That(form.Problem).IsEqualTo("Type a title.");
        await Assert.That(form.IsReviewing).IsFalse();
        await Assert.That(story.Actions.ConfirmCommand.CanExecute(null)).IsFalse();
        await Assert.That(story.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [Arguments("Other Project")]
    [Arguments(null)]
    public async Task A_parent_that_is_not_known_to_be_in_this_project_is_not_offered(string? project)
    {
        await using var story = await Story.OpenAsync();
        story.Actions.CancelCommand.Execute(null);
        await story.Run;
        story.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("workitemsbatch", StringComparison.Ordinal) ? OtherProjectTests.WithProject(text, 4090, project) : text;

        await story.ReopenAsync();

        await Assert.That(story.Form.Parents.All.Select(p => p.ToString())).IsEquivalentTo(["None"]);
        await Assert.That(story.Form.Fill("parent:4090")).IsFalse();
    }

    [Test]
    public async Task Opening_reads_seven_times_and_typing_reads_nothing_and_the_check_and_the_create_are_one_request_each()
    {
        await using var story = await Story.OpenAsync();
        var read = story.Fixtures.Requests.Skip(story.Before).ToList();

        // The team's iterations, areas, settings and backlog configuration now, the type's fields, the parents' WIQL and their batch; who is signed in is asked once a
        // connection.
        await Assert.That(read.Where(r => !r.Contains("connectionData", StringComparison.Ordinal)).Count()).IsEqualTo(7);

        var opened = story.Fixtures.Requests.Count;
        story.Form.TitleText = "Let a customer pay an invoice by card";
        story.Form.Description = "Cards only.";
        await Assert.That(story.Fixtures.Requests.Count).IsEqualTo(opened);

        await story.ReviewAsync();
        await Assert.That(story.Fixtures.Requests.Count).IsEqualTo(opened + 1);
        await story.CreateAsync();
        var writes = story.Sent().ToList();
        await Assert.That(writes.Select(w => w.Method)).IsEquivalentTo(["POST", "POST", "PATCH"], CollectionOrdering.Matching);
        await Assert.That(writes[0].Uri).IsEqualTo($"{CreateUri}?validateOnly=true&api-version=7.2-preview.3");
        await Assert.That(writes[1].Uri).IsEqualTo($"{CreateUri}?api-version=7.2-preview.3");
        await Assert.That(writes[2].Uri).IsEqualTo(ReorderUri);
        await Assert.That(writes[0].Body).IsEqualTo(writes[1].Body);
        await Assert.That(story.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task The_review_shows_the_typed_texts_shortened_with_a_way_to_read_all_of_them()
    {
        await using var story = await Story.OpenAsync();
        var form = story.Form;
        form.TitleText = "Export as CSV";
        form.Description = "One\nTwo\nThree\nFour";
        form.AcceptanceCriteria = "A short one";
        await story.ReviewAsync();

        var (description, acceptance) = (form.Texts[0], form.Texts[1]);
        await Assert.That(description.Heading).IsEqualTo("Description (sent as Markdown)");
        await Assert.That(description.IsLong).IsTrue();
        await Assert.That(description.Shown).DoesNotContain("Four");
        await Assert.That(description.Shown).EndsWith("…");
        await Assert.That(description.ToggleName).IsEqualTo("Show all of the description");
        description.ToggleCommand.Execute(null);
        await Assert.That(description.Shown).IsEqualTo("One\nTwo\nThree\nFour");
        await Assert.That(description.ToggleText).IsEqualTo("Show less");

        await Assert.That(acceptance.IsLong).IsFalse();
        await Assert.That(acceptance.Shown).IsEqualTo("A short one");
        // The review's title says what it is about; no subject repeats it.
        await Assert.That(story.Actions.PendingSubject).IsNull();
    }

    [Test]
    public async Task A_story_with_every_field_is_sent_exactly_as_shown()
    {
        await using var story = await Story.OpenAsync();
        var form = story.Form;
        var me = form.People[1].UniqueName!;
        form.TitleText = "  Pay by \"card\" <now> & later: ö  ";
        await Assert.That(form.Fill("parent:4090")).IsTrue();
        await Assert.That(form.Fill("assignee:Me")).IsTrue();
        form.Description = "As a customer\r\nI want **cards**.";
        form.AcceptanceCriteria = "- A card is taken";
        await story.ReviewAsync();
        var shown = story.Actions.PendingDetails;
        await story.CreateAsync();

        var create = story.Sent().Last(w => w.Method == "POST");
        var body = Json.Read(create.Body);
        await Assert.That(body.Select(o => o.Path)).IsEquivalentTo(
            [
                "/fields/System.Title", "/fields/System.AreaPath", "/fields/System.IterationPath", "/fields/System.AssignedTo",
                "/fields/System.Description", "/multilineFieldsFormat/System.Description",
                "/fields/Microsoft.VSTS.Common.AcceptanceCriteria", "/multilineFieldsFormat/Microsoft.VSTS.Common.AcceptanceCriteria",
                "/relations/-",
            ],
            CollectionOrdering.Matching);
        await Assert.That(body[0].Text).IsEqualTo("Pay by \"card\" <now> & later: ö");
        await Assert.That(body[1].Text).IsEqualTo(@"Sample Project\Web");
        await Assert.That(body[3].Text).IsEqualTo(me);
        await Assert.That(body[4].Text).IsEqualTo("As a customer\nI want **cards**.");
        await Assert.That(body[5].Text).IsEqualTo("Markdown");
        await Assert.That(body[7].Text).IsEqualTo("Markdown");
        await Assert.That(create.Body).Contains(
            """{"rel":"System.LinkTypes.Hierarchy-Reverse","url":"https://dev.azure.com/fabrikam-sample/_apis/wit/workItems/4090"}""");
        await Assert.That(shown).Contains(create.Body);

        // Placed at the top, under its own parent.
        var reorder = story.Sent().Single(w => w.Method == "PATCH");
        await Assert.That(reorder.Body).IsEqualTo("""{"ids":[4301],"parentId":4090,"previousId":0,"nextId":4160}""");
        await Assert.That(shown).Contains("""{"ids":[<the new item's id>],"parentId":4090,"previousId":0,"nextId":4160}""");
    }

    [Test]
    [Arguments("place:bottom", """{"ids":[4301],"parentId":0,"previousId":4168,"nextId":0}""")]
    [Arguments("place:top", """{"ids":[4301],"parentId":0,"previousId":0,"nextId":4160}""")]
    public async Task Each_place_is_one_reorder_after_the_create(string place, string expected)
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await Assert.That(story.Form.Fill(place)).IsTrue();
        await story.ReviewAsync();
        await story.CreateAsync();

        await Assert.That(story.Sent().Single(w => w.Method == "PATCH").Body).IsEqualTo(expected);
        var create = story.Sent().Last(w => w.Method == "POST");
        await Assert.That(create.Body).IsEqualTo(
            $$"""[{"op":"add","path":"/fields/System.Title","value":"A story"},{{Area}},{{Backlog}}]""");
    }

    [Test]
    public async Task A_sprint_turns_place_off_and_sends_no_reorder()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await Assert.That(story.Form.Fill("where:Sprint 25")).IsTrue();
        await Assert.That(story.Form.CanPlace).IsFalse();
        await Assert.That(story.Form.PlaceNote).IsEqualTo(NewStoryRules.PlaceOffSprint);
        await Assert.That(story.Form.Fill("place:bottom")).IsFalse();
        await story.ReviewAsync();
        await Assert.That(story.Actions.PendingDetails).DoesNotContain("workitemsorder");
        await Assert.That(story.Form.Facts).Contains("Place: not set (Azure DevOps decides where it goes)");
        await story.CreateAsync();

        await Assert.That(story.Sent().Any(w => w.Method == "PATCH")).IsFalse();
        await Assert.That(Json.Read(story.Sent().Last().Body).Single(o => o.Path == "/fields/System.IterationPath").Text)
            .IsEqualTo(@"Sample Project\Sprint 25");
        await Assert.That(story.Actions.LastResult!.Message).IsEqualTo("Created User Story 4301 in Sprint 25.");
    }

    [Test]
    public async Task A_refused_check_shows_the_reason_and_offers_nothing_that_would_send()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "Refused by a rule";
        await story.ReviewAsync();

        await Assert.That(story.Form.CheckRefused).IsTrue();
        await Assert.That(story.Form.CheckMessage).Contains("refused the check").And.Contains("TF401320");
        await Assert.That(story.Actions.ConfirmCommand.CanExecute(null)).IsFalse();
        story.Actions.ConfirmCommand.Execute(null);
        await Assert.That(story.Sent().Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_change_after_the_check_needs_the_check_again_and_back_keeps_what_was_typed()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        story.Form.Description = "Text";
        await story.ReviewAsync();
        await Assert.That(story.Form.IsReady).IsTrue();

        story.Actions.BackCommand.Execute(null);
        await Assert.That(story.Form.IsChoosing).IsTrue();
        await Assert.That((story.Form.TitleText, story.Form.Description)).IsEqualTo(("A story", "Text"));
        story.Form.TitleText = "Another story";
        await Assert.That(story.Form.IsReady).IsFalse();

        await story.ReviewAsync();
        await Assert.That(story.Form.IsReady).IsTrue();
        await Assert.That(story.Sent().Count).IsEqualTo(2);
        await Assert.That(story.Sent().Last().Body).Contains("Another story");
    }

    [Test]
    public async Task A_second_confirm_while_sending_creates_one_story()
    {
        await using var story = await Story.OpenAsync();
        var release = new TaskCompletionSource();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        story.Fixtures.Capture.Hold = uri => uri.StartsWith(CreateUri, StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        story.Actions.ConfirmCommand.Execute(null);
        story.Actions.ConfirmCommand.Execute(null);
        await page_new_story_is_refused(story);
        release.SetResult();
        await story.Run;

        await Assert.That(story.Sent().Count(w => w.Method == "POST" && !w.Uri.Contains("validateOnly", StringComparison.Ordinal))).IsEqualTo(1);

        static async Task page_new_story_is_refused(Story story)
        {
            // Starting another one meanwhile opens nothing and reads nothing.
            var requests = story.Fixtures.Requests.Count;
            await story.Page.Backlog.CreateStory();
            await Assert.That(story.Fixtures.Requests.Count).IsEqualTo(requests);
        }
    }

    [Test]
    public async Task A_placing_that_fails_names_the_new_item_and_sends_no_second_create()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        story.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;
        await story.CreateAsync();

        await Assert.That(story.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(story.Actions.LastResult!.Message)
            .StartsWith("User Story 4301 was created but not placed on the backlog. Do not create it again");
        await Assert.That(story.Page.Backlog.KeptDraft).IsNull();
        await Assert.That(story.Sent().Count(w => w.Method == "POST")).IsEqualTo(2);
    }

    [Test]
    public async Task A_placing_without_an_answer_says_it_is_not_known_whether_it_was_placed()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        story.Fixtures.Capture.NoAnswer = (method, _) => method == "PATCH";
        await story.CreateAsync();

        await Assert.That(story.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(story.Actions.LastResult!.Message).StartsWith(
            "User Story 4301 was created, but it is not known whether it was placed on the backlog. Do not create it again");
    }

    [Test]
    public async Task A_placing_accepted_with_an_answer_that_cannot_be_read_is_a_success()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        story.Fixtures.Capture.MapBody = (uri, text) => uri.Contains("/workitemsorder", StringComparison.Ordinal) ? "{" : text;
        await story.CreateAsync();

        await Assert.That(story.Actions.LastResult!.Succeeded).IsTrue();
        await Assert.That(story.Actions.LastResult!.Message).IsEqualTo("Created User Story 4301 on the backlog.");
    }

    [Test]
    [Arguments(HttpStatusCode.BadRequest)]
    [Arguments(HttpStatusCode.NonAuthoritativeInformation)]
    public async Task A_refused_create_says_nothing_was_created_and_keeps_what_was_typed(HttpStatusCode status)
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        story.Fixtures.Capture.Status = (_, _) => status;
        await story.CreateAsync();

        await Assert.That(story.Actions.LastResult!.Message).StartsWith("Nothing was created.");
        await Assert.That(story.Page.Backlog.KeptDraft!.Title).IsEqualTo("A story");
        await Assert.That(story.Sent().Any(w => w.Method == "PATCH")).IsFalse();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_create_with_no_clear_answer_warns_to_look_first_and_warns_again_when_reopened(bool noAnswer)
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        if (noAnswer)
        {
            story.Fixtures.Capture.NoAnswer = (_, _) => true;
        }
        else
        {
            story.Fixtures.Capture.Status = (_, _) => HttpStatusCode.InternalServerError;
        }

        await story.CreateAsync();
        await Assert.That(story.Actions.LastResult!.Message).StartsWith("The User Story may have been created: look at the backlog");
        await Assert.That(story.Sent().Any(w => w.Method == "PATCH")).IsFalse();

        story.Fixtures.Capture.NoAnswer = null;
        story.Fixtures.Capture.Status = null;
        await story.ReopenAsync();
        await Assert.That(story.Form.TitleText).IsEqualTo("A story");
        await Assert.That(story.Actions.PendingWarning).Contains("not known whether the last attempt created");
    }

    [Test]
    public async Task Cancelling_with_text_keeps_it_until_discarded()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "Keep me";
        story.Form.Description = "And me";
        story.Form.Fill("where:Sprint 25");
        story.Actions.CancelCommand.Execute(null);
        await story.Run;

        await Assert.That(story.Actions.LastResult!.Message).Contains("kept until the app closes");
        await story.ReopenAsync();
        await Assert.That((story.Form.TitleText, story.Form.Description, story.Form.Where!.Display))
            .IsEqualTo(("Keep me", "And me", "Sprint 25"));
        story.Actions.CancelCommand.Execute(null);
        await story.Run;

        story.Actions.LastResult!.FollowUp!.Run();
        await story.ReopenAsync();
        await Assert.That(story.Form.TitleText).IsEmpty();
        story.Actions.CancelCommand.Execute(null);
        await story.Run;
        await Assert.That(story.Page.Backlog.KeptDraft).IsNull();
        await Assert.That(story.Sent().Any()).IsFalse();
    }

    [Test]
    [Arguments("scope:everyone", "Created User Story 4301 on the backlog.")]
    [Arguments("scope:mine", "Created User Story 4301 on the backlog. Mine hides it: it is not assigned to you.")]
    [Arguments("filter:text=zzz", "Created User Story 4301 on the backlog. The filter hides it.")]
    public async Task The_notice_says_when_the_view_hides_the_new_story(string view, string expected)
    {
        await using var story = await Story.OpenAsync(view);
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        await story.CreateAsync();

        await Assert.That(story.Actions.LastResult!.Message).IsEqualTo(expected);
    }

    [Test]
    public async Task The_new_story_is_selected_once_the_list_holds_it()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();

        // The read after the create answers with the new story first on the backlog.
        story.Fixtures.Capture.MapBody = (uri, text) =>
            uri.Contains("%24top=401", StringComparison.Ordinal) || uri.Contains("$top=401", StringComparison.Ordinal)
                ? text.Replace("\"workItems\": [", "\"workItems\": [{\"id\": 4301},", StringComparison.Ordinal)
                : uri.Contains("workitemsbatch", StringComparison.Ordinal) && text.Contains("\"id\": 4160", StringComparison.Ordinal)
                    ? text.Replace("\"value\": [", "\"value\": [" + NewItem + ",", StringComparison.Ordinal)
                    : text;
        var source = story.Page.Backlog.Lists!.Source;
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        await story.CreateAsync();
        await refreshed;

        await Assert.That(story.Page.Backlog.Detail.Selected?.Id).IsEqualTo(4301);
    }

    [Test]
    public async Task The_log_holds_no_title_text_or_name()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "SECRET-TITLE";
        story.Form.Description = "SECRET-TEXT";
        story.Form.Fill("assignee:Me");
        var me = story.Form.Assignee!.UniqueName!;
        await story.ReviewAsync();
        story.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;
        await story.CreateAsync();

        var log = story.Services.ReadLog();
        await Assert.That(log).Contains(NewStory.RequestName);
        await Assert.That(log).DoesNotContain("SECRET-TITLE").And.DoesNotContain("SECRET-TEXT").And.DoesNotContain(me)
            .And.DoesNotContain("Refused by the test");
    }

    [Test]
    public async Task Before_the_backlog_is_read_and_in_the_sprints_view_there_is_no_new_story()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenAsync(test);

        await Assert.That(page.StartAction(NewStory.ActionName)).IsFalse();
        await Assert.That(page.Backlog.CanCreateStory).IsFalse();
        await Assert.That(page.Backlog.NewStoryTip).IsEqualTo(NewStory.NotReadReason);
        await page.Backlog.CreateStory();
        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(NewStory.NotReadReason);
    }

    [Test]
    public async Task A_cached_backlog_offers_no_new_story_until_a_read_is_applied()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        (await BacklogViewTests.OpenBacklogAsync(test)).Dispose();

        fixtures.Capture.Status = (_, _) => HttpStatusCode.InternalServerError;
        using var page = await BacklogViewTests.OpenBacklogAsync(test);

        await Assert.That(page.Backlog.Lists!.Value).IsNotNull();
        await Assert.That(page.Backlog.CanCreateStory).IsFalse();
        await Assert.That(page.Backlog.NewStoryTip).IsEqualTo(NewStory.NotReadReason);
        await page.Backlog.CreateStory();
        await Assert.That(test.Services.Actions.Pending).IsNull();
    }

    [Test]
    public async Task A_backlog_that_changed_since_the_check_needs_the_check_again_and_sends_what_is_then_shown()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        await Assert.That(story.Actions.CanConfirm).IsTrue();

        // Another story is now first on the backlog.
        story.Fixtures.Capture.MapBody = FirstOnTheBacklog;
        await RefreshAsync(story);

        await Assert.That(story.Actions.CanConfirm).IsFalse();
        await Assert.That(story.Actions.PendingWarning).Contains("The backlog changed");
        await Assert.That(story.Form.State).IsEqualTo(DryRunState.Changed);
        await Assert.That(story.Actions.PendingDetails).Contains("\"nextId\":4301");

        story.Form.CheckCommand.Execute(null);
        await story.Form.WhenCheckedAsync();
        await story.CreateAsync();
        await Assert.That(story.Sent().Single(w => w.Method == "PATCH").Body).Contains("\"nextId\":4301");
    }

    [Test]
    public async Task A_row_the_user_picks_after_creating_keeps_the_selection()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        var release = new TaskCompletionSource();
        story.Fixtures.Capture.MapBody = FirstOnTheBacklog;
        story.Fixtures.Capture.Hold = uri => uri.Contains("top=401", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        var source = story.Page.Backlog.Lists!.Source;
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        await story.CreateAsync();

        var picked = story.Page.Backlog.Detail.Selection.Move(1)!.Id;
        release.SetResult();
        await refreshed;

        await Assert.That(story.Page.Backlog.VisibleRows().Any(r => r.Id == 4301)).IsTrue();
        await Assert.That(story.Page.Backlog.Detail.Selected?.Id).IsEqualTo(picked);
    }

    [Test]
    public async Task A_picker_that_writes_nothing_still_needs_the_check_again()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        story.Form.Fill("parent:4090");
        await story.ReviewAsync();
        await Assert.That(story.Actions.CanConfirm).IsTrue();

        story.Form.Parent = null;

        await Assert.That(story.Actions.CanConfirm).IsFalse();
        await Assert.That(story.Form.State).IsEqualTo(DryRunState.Changed);
    }

    [Test]
    public async Task An_unexpected_failure_while_opening_is_reported_by_its_type_only()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        fixtures.Capture.Hold = uri => uri.Contains("teamfieldvalues", StringComparison.Ordinal)
            ? Task.FromException(new InvalidOperationException("SECRET-DETAIL"))
            : Task.CompletedTask;
        TeamReads.For(page.Backlog.Connection, test.Services.Time).Outdate();

        await page.Backlog.CreateStory();

        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(test.Services.Actions.LastResult!.Message)
            .IsEqualTo("Could not open new user story. It failed unexpectedly (InvalidOperationException).");
        await Assert.That(test.ReadLog()).DoesNotContain("SECRET-DETAIL");
    }

    [Test]
    public async Task A_failure_after_an_accepted_create_does_not_read_as_a_failed_create()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        var context = await NewStory.ReadAsync(
            page.Backlog.Connection,
            page.Backlog.Lists!.Value!,
            new WorkItemStatesCache(page.Backlog.Connection, test.Services.Sync.Store, test.Services.Time),
            test.Services.Time,
            CancellationToken.None);
        var failures = new List<Exception>();
        var form = new NewStoryForm(context)
        {
            Success = _ => throw new InvalidOperationException(),
            Created = _ => throw new InvalidOperationException(),
            AfterFailed = failures.Add,
        };
        form.TitleText = "A story";
        form.Review();
        await form.WhenCheckedAsync();

        await form.SendAsync(CancellationToken.None);

        await Assert.That(form.SuccessMessage).IsEqualTo("Created User Story 4301.");
        await Assert.That(failures.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Emptying_the_form_and_closing_drops_the_warning_about_an_earlier_attempt()
    {
        await using var story = await Story.OpenAsync();
        story.Form.TitleText = "A story";
        await story.ReviewAsync();
        story.Fixtures.Capture.Status = (_, _) => HttpStatusCode.InternalServerError;
        await story.CreateAsync();
        story.Fixtures.Capture.Status = null;

        await story.ReopenAsync();
        await Assert.That(story.Actions.PendingWarning).Contains("Empty the fields and close");
        story.Form.TitleText = string.Empty;
        story.Actions.CancelCommand.Execute(null);
        await story.Run;

        await story.ReopenAsync();
        await Assert.That(story.Actions.PendingWarning).IsNull();
    }

    [Test]
    public async Task The_texts_suggest_people_and_items_and_send_a_chosen_person_by_id()
    {
        await using var story = await Story.OpenAsync();
        story.Form.Fill("title:A story");
        story.Form.Fill("description:Ask @robin");
        await ChooseAsync(story.Form.DescriptionMentions, text => story.Form.Description = text);
        story.Form.Fill("acceptance:After #4101 is done");
        await Assert.That(story.Form.Description).IsEqualTo("Ask @Robin Sample ");
        await Assert.That(story.Form.DescriptionRanges).IsEquivalentTo([(4, 13)], CollectionOrdering.Matching);
        await Assert.That(story.Form.Texts.Select(t => t.Note ?? "nothing")).IsEquivalentTo(
            ["Mentions Robin Sample.", "Names work item #4101, which Azure DevOps may link to this one."], CollectionOrdering.Matching);

        // Closed and opened again: the person is still the one chosen.
        story.Actions.CancelCommand.Execute(null);
        await story.Run;
        await story.ReopenAsync();
        await Assert.That(story.Form.Description).IsEqualTo("Ask @Robin Sample ");

        await story.ReviewAsync();
        await story.CreateAsync();
        var sent = story.Sent().Where(b => b.Uri.Contains("workitems/$", StringComparison.Ordinal)).ToList();
        await Assert.That(sent.Count).IsEqualTo(2);
        await Assert.That(sent.All(b => Json.Read(b.Body).Any(o => o.Text == "Ask @<5A3C1E00-0000-4000-8000-000000000002>"))).IsTrue();
        await Assert.That(sent.All(b => Json.Read(b.Body).Any(o => o.Text == "After #4101 is done"))).IsTrue();
        await Assert.That(story.Fixtures.Handler.Unmapped).IsEmpty();
    }

    // Chooses the first person suggested at the end of the text, as Enter does.
    private static async Task ChooseAsync(TextMentions mentions, Action<string> type)
    {
        var suggestions = mentions.Session.Suggestions;
        suggestions.Update(mentions.Session.Draft.Text.Length, typed: true);
        await suggestions.WhenLoadedAsync();
        type(mentions.Session.Put(suggestions.Accept()!).Text);
    }

    // The read answers with the new story first on the backlog.
    private static string FirstOnTheBacklog(string uri, string text) =>
        uri.Contains("top=401", StringComparison.Ordinal)
            ? text.Replace("\"workItems\": [", "\"workItems\": [{\"id\": 4301},", StringComparison.Ordinal)
            : uri.Contains("workitemsbatch", StringComparison.Ordinal) && text.Contains("\"id\": 4160", StringComparison.Ordinal)
                ? text.Replace("\"value\": [", "\"value\": [" + NewItem + ",", StringComparison.Ordinal)
                : text;

    private static async Task RefreshAsync(Story story)
    {
        var source = story.Page.Backlog.Lists!.Source;
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed;
    }

    private const string NewItem =
        """{"id":4301,"rev":1,"fields":{"System.Id":4301,"System.WorkItemType":"User Story","System.Title":"A story","System.State":"New","System.IterationPath":"Sample Project","System.ChangedDate":"2026-12-14T09:30:00Z"}}""";

    // The page on the Backlog view with the New user story dialog open.
    private sealed class Story : IAsyncDisposable
    {
        public required DefaultFixtures Fixtures { get; init; }

        public required TestServices Services { get; init; }

        public required SprintsViewModel Page { get; init; }

        public int Before { get; private set; }

        public Task Run { get; private set; } = Task.CompletedTask;

        public ActionPipeline Actions => Services.Services.Actions;

        public ActionRequest Pending => Actions.Pending!;

        public NewStoryForm Form => (NewStoryForm)Actions.PendingForm!;

        public static async Task<Story> OpenAsync(string? view = null)
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            var page = await BacklogViewTests.OpenBacklogAsync(test);
            if (view is not null)
            {
                page.StartAction(view);
            }

            var story = new Story { Fixtures = fixtures, Services = test, Page = page };
            await story.ReopenAsync();
            return story;
        }

        public async Task ReopenAsync()
        {
            Before = Fixtures.Requests.Count;
            Run = Page.Backlog.CreateStory();
            await Page.Backlog.StoryPrepared;
        }

        // The writes: the create, its check and the reorder.
        public IEnumerable<(string Method, string Uri, string Body)> Sent() =>
            Fixtures.Bodies.Where(b => b.Uri.Contains("/_apis/wit/workitems/$", StringComparison.Ordinal)
                || b.Uri.Contains("/_apis/work/workitemsorder", StringComparison.Ordinal));

        public async Task ReviewAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            await Form.WhenCheckedAsync();
        }

        public async Task CreateAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            await Run;
        }

        public async ValueTask DisposeAsync()
        {
            Fixtures.Capture.Hold = null;
            Actions.CancelCommand.Execute(null);
            await Run;
            Page.Dispose();
            Services.Dispose();
            Fixtures.Dispose();
        }
    }

    private sealed record Operation(string Path, string? Text);

    private static class Json
    {
        public static IReadOnlyList<Operation> Read(string body)
        {
            using var document = System.Text.Json.JsonDocument.Parse(body);
            return [.. document.RootElement.EnumerateArray().Select(o => new Operation(
                o.GetProperty("path").GetString()!,
                o.GetProperty("value") is { ValueKind: System.Text.Json.JsonValueKind.String } value ? value.GetString() : null))];
        }
    }
}
