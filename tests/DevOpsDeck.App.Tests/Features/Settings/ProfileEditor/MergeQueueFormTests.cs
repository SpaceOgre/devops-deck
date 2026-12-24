using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using Microsoft.Extensions.Time.Testing;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// Settings › Team profile › Merge queue: every field of the section, its texts as rows written without expressions, and
/// what the pull requests already read would say. Opening it changes nothing, an expression it cannot show stays word for
/// word, and it sends no request.
/// </summary>
public class MergeQueueFormTests
{
    private const string Queue = """
        {
            // The train's own check.
            "statusContext": "release-train/position",
            "priorityLabel": "express",
            "runTag": "train-run",
            "joinedBy": "autoComplete",
            "priorityNote": "The train reads the label when it next leaves.",
            "joinNote": "Boarding is always by the last car.",
            "waitingActivity": "^next departure",
            "statuses": [
              { "means": "removed", "state": "failed" },
              { "means": "placed", "text": "^Car (?<place>\\d+)(?<priority> express)?: (?<activity>.+)$" },
              { "means": "waiting", "text": "^On the platform, (?<activity>.+)$", "state": "pending" },
              { "means": "left", "text": "^No (ticket|pass)" }
            ]
          }
        """;

    [Test]
    public async Task Every_field_is_shown_and_opening_the_form_changes_no_character()
    {
        using var test = new Setup();
        var form = test.Form;
        var before = test.Draft.Text;
        test.Post(1, "Car 2: departing");
        form.IsShown = true;

        await Assert.That((form.IsOn, form.StatusContext, form.PriorityLabel, form.RunTag)).IsEqualTo((true, "release-train/position", "express", "train-run"));
        await Assert.That(form.JoinedBy!.Text).IsEqualTo("Auto-complete is set");
        await Assert.That((form.PriorityNote, form.JoinNote)).IsEqualTo(("The train reads the label when it next leaves.", "Boarding is always by the last car."));
        await Assert.That(form.WaitingActivity.Text).IsEqualTo("next departure{anything}");
        await Assert.That(form.Rows.Select(Describe)).IsEquivalentTo(
        [
            "text 1:  | Failed | Removed from queue",
            "text 2: Car {place}{priority: express}: {activity} | Any | In the queue",
            "text 3: On the platform, {activity} | Pending | Not ready yet",
            "text 4: expression ^No (ticket|pass) | Any | Not in the queue",
        ], CollectionOrdering.Matching);
        await Assert.That(form.KeptNote).IsNull();
        await Assert.That(test.Draft.Text).IsEqualTo(before);
        await Assert.That(test.Draft.IsDirty).IsFalse();
    }

    [Test]
    public async Task A_change_in_one_row_leaves_the_others_and_the_kept_expression_word_for_word()
    {
        using var test = new Setup();
        var form = test.Form;
        form.Rows[1].Field.Text = "Wagon {place}: {activity}";
        form.Rows[2].State = MergeQueueStatusRow.KnownStates[0];
        form.Rows[2].Meaning = MergeQueueStatusRow.KnownMeanings.Single(m => m.Text == "Not in the queue");

        await Assert.That(test.Settings.Statuses!.AsEnumerable()).IsEquivalentTo(
        [
            new MergeQueueStatusEntry("removed", State: "failed"),
            new("placed", @"^Wagon (?<place>\d+): (?<activity>.+)$"),
            new("left", "^On the platform, (?<activity>.+)$"),
            new("left", "^No (ticket|pass)"),
        ], CollectionOrdering.Matching);
        await Assert.That(test.Draft.CanApply).IsTrue();

        // Nothing is applied before Apply.
        await Assert.That(test.Draft.AppliedText).DoesNotContain("Wagon");
    }

    [Test]
    public async Task An_expression_is_edited_as_one_and_becomes_a_text_only_when_asked()
    {
        using var test = new Setup();
        var field = test.Form.Rows[3].Field;
        await Assert.That((field.IsExpression, field.Expression, field.CanShowAsText)).IsEqualTo((true, "^No (ticket|pass)", false));

        field.Expression = "^No (ticket|pass|seat)";
        await Assert.That(test.Settings.Statuses![3].Text).IsEqualTo("^No (ticket|pass|seat)");
        field.Expression = "^No seat";
        await Assert.That((field.IsExpression, field.CanShowAsText)).IsEqualTo((true, true));

        field.ShowAsText();
        await Assert.That((field.IsExpression, field.Text)).IsEqualTo((false, "No seat{anything}"));
        await Assert.That(test.Settings.Statuses![3].Text).IsEqualTo("^No seat");
    }

    [Test]
    public async Task Rows_are_added_moved_and_removed_and_an_empty_list_is_left_out()
    {
        using var test = new Setup();
        var form = test.Form;
        form.Rows[1].MoveUp();
        await Assert.That(test.Settings.Statuses!.Select(s => s.Means!)).IsEquivalentTo(["placed", "removed", "waiting", "left"], CollectionOrdering.Matching);
        await Assert.That((form.Rows[0].CanMoveUp, form.Rows[0].CanMoveDown, form.Rows[3].CanMoveDown)).IsEqualTo((false, true, false));
        form.Rows[2].MoveDown();
        await Assert.That(form.Rows[2].Field.IsExpression).IsTrue();

        form.Add();
        await Assert.That(form.Rows[4].Error).IsEqualTo("Write the text, or choose the check's state: this fits nothing yet.");
        await Assert.That(test.Draft.CanApply).IsFalse();
        form.Rows[4].Field.Text = "Boarding";
        await Assert.That(form.Rows[4].Error).IsNull();
        await Assert.That(test.Settings.Statuses![4]).IsEqualTo(new MergeQueueStatusEntry("waiting", "^Boarding$"));

        while (form.Rows.Count > 0)
        {
            form.Rows[0].Remove();
        }

        await Assert.That(form.IsEmpty).IsTrue();
        await Assert.That(test.Settings.Statuses).IsNull();

        for (var i = 0; i < MergeQueueExpression.MaxEntries; i++)
        {
            await Assert.That(form.AddCommand.CanExecute(null)).IsTrue();
            form.Add();
        }

        await Assert.That(form.AddCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task Errors_stand_at_their_row_and_field_in_the_forms_words()
    {
        using var test = new Setup();
        var form = test.Form;
        form.Rows[1].Field.Text = "Car: {activity}";
        await Assert.That(form.Rows[1].Error).IsEqualTo("“In the queue” needs the place: put {place} in the text, where the number in line stands.");
        await Assert.That(form.Rows.Where((_, i) => i != 1).Select(r => r.Error ?? "none")).IsEquivalentTo(["none", "none", "none"]);
        form.Rows[1].Field.Text = "Car {place}";

        form.Rows[3].Field.Expression = "^No (ticket";
        await Assert.That(form.Rows[3].Error).Contains("it cannot be read");
        await Assert.That(form.Rows[3].Field.Expression).IsEqualTo("^No (ticket");
        form.Rows[3].Remove();

        form.StatusContext = "";
        await Assert.That(form.StatusContextError).Contains("has no \"statusContext\"");
        form.StatusContext = "release-train/position";
        await Assert.That(test.Draft.CanApply).IsTrue();
    }

    [Test]
    public async Task Words_the_form_does_not_know_and_other_properties_are_kept_and_named()
    {
        using var test = new Setup("""{ "statusContext": "a/b", "joinedBy": "vote", "later": 1, "statuses": [ { "means": "parked", "state": "odd", "text": "^x$", "more": true } ] }""");
        var form = test.Form;
        var before = test.Draft.Text;
        await Assert.That((form.JoinedBy!.Text, form.Rows[0].Meaning!.Text, form.Rows[0].State!.Text)).IsEqualTo(("vote", "parked", "odd"));
        await Assert.That(form.KeptNote).IsEqualTo("Also has later: kept as it is; Edit as JSON changes it.");
        await Assert.That(form.Rows[0].KeptNote).IsEqualTo("Also has more: kept as it is; Edit as JSON changes it.");
        await Assert.That(form.JoinedByError).IsNotNull();
        await Assert.That(form.Rows[0].Error).IsNotNull();
        form.IsShown = true;
        await Assert.That(test.Draft.Text).IsEqualTo(before);

        form.Rows[0].Meaning = MergeQueueStatusRow.KnownMeanings[2];
        var entry = JsonNode.Parse(test.Draft.Text, documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!["mergeQueue"]!["statuses"]![0]!;
        await Assert.That(entry.ToJsonString()).IsEqualTo("""{"means":"left","state":"odd","text":"^x$","more":true}""");
    }

    [Test]
    public async Task The_box_reads_the_posted_texts_with_the_form_as_it_stands()
    {
        using var test = new Setup();
        var form = test.Form;
        test.Post(10, "Car 1 express: departing");
        test.Post(11, "On the platform, missing: a review");
        test.Post(12, "Taken off the train", GitStatusState.Failed);
        test.Post(13, "The train is being serviced");
        test.Post(14, "Car 2: next departure, once main is clear");
        test.Post(15, "Passed", context: "quality/gate");
        form.IsShown = true;

        await Assert.That(form.Readings.Rows.Select(r => $"{r.Id} {r.Text} > {r.Result}")).IsEquivalentTo(
        [
            "!14 Car 2: next departure, once main is clear > Place 2, waiting its turn, next departure, once main is clear",
            "!13 The train is being serviced > Not described: shown as posted",
            "!12 Taken off the train > Removed from queue",
            "!11 On the platform, missing: a review > Not ready yet: missing: a review",
            "!10 Car 1 express: departing > Place 1, priority, departing",
        ], CollectionOrdering.Matching);
        await Assert.That(form.Readings.Note).IsEqualTo("No row fits 1 text.");
        await Assert.That(form.Rows.Select(r => r.FitsText ?? "nothing")).IsEquivalentTo(
        [
            "Fits 1 now: Taken off the train",
            "Fits 2 now, such as: Car 2: next departure, once main is clear",
            "Fits 1 now: On the platform, missing: a review",
            "Fits none now",
        ], CollectionOrdering.Matching);

        // As typed, and as a pull request is read again.
        form.Rows[3].Field.Expression = "^The train";
        await Assert.That(form.Readings.Rows[1].Result).IsEqualTo("Not in the queue");
        await Assert.That(form.Readings.Note).IsNull();
        test.Post(13, "Car 3: boarding");
        await Assert.That(form.Readings.Rows[1].Result).IsEqualTo("Place 3, boarding");

        // The page reads them with the same code: what the box says is what a pull request says once it is applied.
        var applied = MergeQueueStatus.Find(PostedStatuses.For(test.Fixtures.Connection).All.Single(p => p.PullRequest == 14).Latest, test.Settings)!;
        await Assert.That((applied.Place, applied.IsWaitingItsTurn)).IsEqualTo((2, true));
    }

    [Test]
    public async Task With_nothing_to_read_the_box_says_why()
    {
        using var test = new Setup();
        var form = test.Form;
        form.IsShown = true;
        await Assert.That(form.Readings.Note).StartsWith("No pull request has been read yet");
        await Assert.That(form.Rows[0].FitsText).IsNull();

        test.Post(1, "Passed", context: "quality/gate");
        await Assert.That(form.Readings.Note).IsEqualTo("None of the 1 pull request read has this check.");
        form.StatusContext = "";
        await Assert.That(form.Readings.Note).IsEqualTo("Choose the check first.");
        test.Draft.SetText("{");
        await Assert.That(form.Readings.Note).IsEqualTo("Shown again once the profile can be read.");
    }

    [Test]
    public async Task The_check_is_picked_from_those_on_the_pull_requests_read()
    {
        using var test = new Setup();
        var field = test.Form.StatusContextField;
        test.Form.IsShown = true;
        await Assert.That((field.Warning, field.Note)).IsEqualTo((null, null));

        test.Post(1, "Passed", context: "quality/gate");
        test.Post(2, "Passed", context: "quality/gate");
        test.Post(2, "Passed", context: "quality/gate", and: "Car 1: departing");
        await Assert.That(field.Matches.Select(m => $"{m.Value} {m.Detail}")).IsEquivalentTo(
            ["quality/gate on 2 pull requests", "release-train/position on 1 pull request"], CollectionOrdering.Matching);
        field.Text = "quality/gat";
        await Assert.That(field.Warning).Contains("Not among the checks on your pull requests");
        await Assert.That(test.Settings.StatusContext).IsEqualTo("quality/gat");
    }

    [Test]
    public async Task A_part_goes_in_where_the_caret_is_and_an_unknown_word_is_text_with_a_warning()
    {
        using var test = new Setup();
        var field = test.Form.Rows[2].Field;
        field.Text = "Row : here";
        field.Caret = 4;
        var inserted = 0;
        field.Inserted += (_, _) => inserted++;
        field.PartEntries[0].Run();
        await Assert.That((field.Text, field.Caret, inserted)).IsEqualTo(("Row {place}: here", 11, 1));
        field.PartEntries[2].Run();
        await Assert.That(field.Text).IsEqualTo("Row {place}{priority: express}: here");
        await Assert.That(field.PartRanges).IsEquivalentTo([(4, 7), (11, 19)], CollectionOrdering.Matching);

        field.Text = "Row {plaice}";
        await Assert.That(field.Warning).Contains("{plaice}");
        await Assert.That(MergeQueueText.Parse(field.Text).ToExpression()).IsEqualTo(test.Settings.Statuses![2].Text);
    }

    [Test]
    public async Task Turned_off_and_on_the_section_comes_back_and_a_new_one_starts_empty()
    {
        using var test = new Setup();
        test.Form.IsOn = false;
        await Assert.That(test.Draft.Profile!.MergeQueue).IsNull();
        test.Form.IsOn = true;
        await Assert.That(test.Form.Rows).Count().IsEqualTo(4);

        using var other = new Setup(queue: null);
        await Assert.That(other.Form.IsOn).IsFalse();
        other.Form.IsOn = true;
        await Assert.That((other.Form.StatusContext, other.Form.IsEmpty)).IsEqualTo((string.Empty, true));
        await Assert.That(other.Form.StatusContextError).IsNotNull();
    }

    [Test]
    public async Task Nothing_is_sent_and_a_closed_form_no_longer_listens()
    {
        using var test = new Setup();
        var before = test.Fixtures.Requests.Count;
        test.Form.IsShown = true;
        test.Post(1, "Car 1: departing");
        test.Form.Rows[1].Field.Text = "Car {place}: {activity}";
        test.Form.Dispose();
        test.Post(2, "Car 2: departing");
        await Assert.That(test.Form.Readings.Rows).Count().IsEqualTo(1);
        await Assert.That(test.Fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task A_hidden_form_does_not_listen_and_catches_up_when_shown()
    {
        using var test = new Setup();
        test.Form.IsShown = true;
        test.Post(1, "Car 1: departing");
        test.Form.IsShown = false;
        test.Post(2, "Car 2: departing");
        await Assert.That(test.Form.Readings.Rows).Count().IsEqualTo(1);
        test.Form.IsShown = true;
        await Assert.That(test.Form.Readings.Rows).Count().IsEqualTo(2);
        test.Post(3, "Car 3: departing");
        await Assert.That(test.Form.Readings.Rows).Count().IsEqualTo(3);
    }

    [Test]
    public async Task A_null_entry_becomes_one_with_the_first_change_and_another_kind_of_value_cannot_be_changed()
    {
        using var test = new Setup("""{ "statusContext": "a/b", "statuses": [ null, 5, { "means": "left", "text": "^No ticket" } ] }""");
        var before = test.Draft.Text;
        var rows = test.Form.Rows;
        test.Form.IsShown = true;
        await Assert.That(test.Draft.Text).IsEqualTo(before);
        await Assert.That(rows.Select(r => r.IsEditable)).IsEquivalentTo([true, false, true], CollectionOrdering.Matching);
        await Assert.That(rows[1].KeptNote).Contains("Edit as JSON");

        rows[0].Field.Text = "Car {place}";
        rows[0].Meaning = MergeQueueStatusRow.KnownMeanings.Single(m => m.Text == "In the queue");
        rows[1].Remove();
        await Assert.That(test.Settings.Statuses!.AsEnumerable()).IsEquivalentTo(
            [new MergeQueueStatusEntry("placed", @"^Car (?<place>\d+)$"), new("left", "^No ticket")], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_box_says_when_the_pull_requests_were_read()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 41, 0, TimeSpan.Zero));
        var posted = new PostedStatuses(time);
        using var form = new MergeQueueForm(ProfileSamples.Draft(ProfileSamples.Small), new ProfileLookups(new Source(posted), time));
        form.IsShown = true;
        await Assert.That(form.Readings.ReadText).IsEqualTo("Changes as you type");
        posted.Keep(1, []);
        await Assert.That(form.Readings.ReadText).IsEqualTo("Read at 09:41, changes as you type");
        time.Advance(TimeSpan.FromMinutes(30));
        posted.Keep(2, []);
        await Assert.That(form.Readings.ReadText).IsEqualTo("Read between 09:41 and 10:11, changes as you type");
        time.Advance(TimeSpan.FromDays(1));
        posted.Keep(3, []);
        time.Advance(TimeSpan.FromDays(1));
        form.IsShown = false;
        form.IsShown = true;
        await Assert.That(form.Readings.ReadText).IsEqualTo("Read at 11 Dec 10:11, changes as you type");
    }

    [Test]
    public async Task An_expression_is_made_once_however_often_the_form_is_checked()
    {
        // Every key typed checks and tries all of them: making each anew took over 100 ms with 50 rows.
        const string Pattern = "^Made once (?<activity>.+)$";
        var first = MergeQueueExpression.Read(Pattern, out var error);
        await Assert.That(error).IsNull();
        await Assert.That(MergeQueueExpression.Read(Pattern, out _)).IsSameReferenceAs(first);
        await Assert.That(MergeQueueExpression.Read("^(", out error)).IsNull();
        await Assert.That(error).Contains("cannot be read");
    }

    private static string Describe(MergeQueueStatusRow row) =>
        $"{row.Name}: {(row.Field.IsExpression ? $"expression {row.Field.Expression}" : row.Field.Text)} | {row.State!.Text} | {row.Meaning!.Text}";

    /// <summary>The form over a draft whose merge queue is <paramref name="queue"/>, and pull requests' statuses as if read.</summary>
    private sealed class Setup : IDisposable
    {
        public Setup(string? queue = Queue)
        {
            var section = "\"mergeQueue\": { \"statusContext\": \"release-train/position\" }";
            Draft = ProfileSamples.Draft(ProfileSamples.Small.Replace(section, queue is null ? "\"other\": 1" : $"\"mergeQueue\": {queue}", StringComparison.Ordinal));
            Form = new MergeQueueForm(Draft, new ProfileLookups(new Source(PostedStatuses.For(Fixtures.Connection)), new FakeTimeProvider()));
        }

        public DefaultFixtures Fixtures { get; } = new();

        public ProfileDraft Draft { get; }

        public MergeQueueForm Form { get; }

        public MergeQueueSettings Settings => Draft.Profile!.MergeQueue!;

        public void Post(int pullRequest, string text, GitStatusState state = GitStatusState.Pending, string context = "release-train/position", string? and = null)
        {
            var statuses = new List<GitPullRequestStatus> { Status(1, text, state, context) };
            if (and is not null)
            {
                statuses.Add(Status(2, and, state, "release-train/position"));
            }

            PostedStatuses.For(Fixtures.Connection).Keep(pullRequest, statuses);
        }

        public void Dispose()
        {
            Form.Dispose();
            Fixtures.Dispose();
        }

        private static GitPullRequestStatus Status(int id, string text, GitStatusState state, string context) =>
            new(id, state, text, new(context.Split('/')[0], context.Split('/')[1]), null, null);
    }

    private sealed class Source(PostedStatuses posted) : IProfileLookupSource
    {
        public PostedStatuses? Posted => posted;

        public Task<PickLoad> PipelinesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PickLoad> RepositoriesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PickLoad> WorkItemFieldsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PickLoad> StagesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
