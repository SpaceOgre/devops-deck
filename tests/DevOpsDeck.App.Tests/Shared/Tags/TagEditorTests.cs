using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Tags;

/// <summary>The tag picker on !4821 of the default fixtures (tags Frontend and Backend), the project's tags beside it.</summary>
public class TagEditorTests
{
    [Test]
    public async Task The_list_offers_the_project_s_tags_but_those_it_has_and_the_priority_label()
    {
        using var test = await TestEditor.CreateAsync();

        await Assert.That(test.Editor.Open()).IsTrue();
        await test.Editor.Loading;

        var names = test.Editor.Choices.Select(c => c.Name).ToList();
        await Assert.That(names).Contains("Export");
        await Assert.That(names).DoesNotContain("Backend");
        await Assert.That(names).DoesNotContain("express");
        await Assert.That(test.Editor.Choices[0].Detail).IsEqualTo("used in this project");
        await Assert.That(test.Editor.CreateText).IsNull();
    }

    [Test]
    public async Task Typing_filters_and_a_new_name_is_offered_to_create_but_another_case_is_not()
    {
        using var test = await TestEditor.CreateAsync();
        test.Editor.Open("exp");
        await test.Editor.Loading;

        await Assert.That(test.Editor.Choices.Select(c => c.Name)).IsEquivalentTo(["Export", "Experiment"]);
        await Assert.That(test.Editor.CreateText).IsEqualTo("Create the tag “exp”…");

        test.Editor.Query = "EXPORT";
        await Assert.That(test.Editor.Choices.Select(c => c.Name)).IsEquivalentTo(["Export"]);
        await Assert.That(test.Editor.CreateText).IsNull();

        test.Editor.Query = "a,b";
        await Assert.That(test.Editor.CreateText).IsNull();
        await Assert.That(test.Editor.Note).IsEqualTo("A tag cannot contain a comma or a semicolon.");

        test.Editor.Query = "Express";
        await Assert.That(test.Editor.CreateText).IsNull();
        await Assert.That(test.Editor.Note).Contains("use Make priority or Remove priority");
    }

    [Test]
    public async Task The_priority_label_is_neither_removable_nor_added_by_name()
    {
        using var test = await TestEditor.CreateAsync(["Frontend", "express"]);

        await Assert.That(test.Editor.Chips.Single(c => c.Name == "express").CanRemove).IsFalse();
        await Assert.That(test.Editor.Chips.Single(c => c.Name == "Frontend").RemoveName).IsEqualTo("Remove the tag Frontend");
        await Assert.That(test.Editor.Remove("Express")).IsFalse();
        await Assert.That(test.Editor.Add("express")).IsFalse();
        await Assert.That(test.Fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task Two_ticked_tags_are_sent_on_closing_each_with_its_own_undo()
    {
        using var test = await TestEditor.CreateAsync();
        var editor = test.Editor;
        editor.Open("Export");
        await editor.Loading;
        editor.Activate();
        editor.Query = "exp";
        // Experiment comes before Export in the project's list, so it is highlighted first.
        editor.Activate();
        await Assert.That(editor.TickedText).IsEqualTo("Adds on closing: Export, Experiment");

        editor.Commit();
        await editor.Sending;

        var result = test.Pipeline.LastResult!;
        await Assert.That(result.FollowUp!.Label).IsEqualTo("Undo Export");
        await Assert.That(result.MoreUndos.Select(u => u.Label)).IsEquivalentTo(["Undo Experiment"]);
        await Assert.That(test.Pipeline.PendingUndos.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_connection_change_between_two_sends_stops_the_batch()
    {
        using var test = await TestEditor.CreateAsync();
        var first = TagPullRequest.Add(test.Fixtures.Connection, test.Pr, "Export", _ => test.Pipeline.ForgetUndo(), () => null, null);
        var second = TagPullRequest.Add(test.Fixtures.Connection, test.Pr, "Experiment", _ => { }, () => null, null);

        await test.Pipeline.RunEachAsync([("Export", first), ("Experiment", second)]);

        await Assert.That(test.Fixtures.Bodies.Count).IsEqualTo(1);
        await Assert.That(test.Pipeline.LastResult!.Message).IsEqualTo("Added the tag Export to !4821.\nThe connection or profile changed. Not sent: Experiment.");
        await Assert.That(test.Pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task Running_one_undo_keeps_the_others_offered()
    {
        using var test = await TestEditor.CreateAsync();
        var first = TagPullRequest.Add(test.Fixtures.Connection, test.Pr, "Export", _ => { }, () => null, null);
        var second = TagPullRequest.Add(test.Fixtures.Connection, test.Pr, "exp", _ => { }, () => null, null);
        await test.Pipeline.RunEachAsync([("Export", first), ("exp", second)]);
        var other = test.Pipeline.PendingUndos[1];

        test.Pipeline.RunUndo(test.Pipeline.PendingUndos[0]);
        await test.Pipeline.LastRun;
        await Wait.UntilAsync(() => test.Pipeline.PendingUndos.Contains(other));

        await Assert.That(test.Pipeline.PendingUndos).Contains(other);
    }

    [Test]
    public async Task Escape_with_nothing_ticked_sends_nothing_and_another_item_discards_the_ticks()
    {
        using var test = await TestEditor.CreateAsync();
        var editor = test.Editor;
        editor.Open();
        await editor.Loading;
        editor.Commit();
        await editor.Sending;

        editor.Open("Export");
        await editor.Loading;
        editor.Activate();
        editor.Show(test.Target(["Frontend"], key: "pr:other"));
        await editor.Sending;

        await Assert.That(editor.IsPickerOpen).IsFalse();
        await Assert.That(test.Fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task The_project_s_tags_are_read_once_and_again_after_F5()
    {
        using var test = await TestEditor.CreateAsync();
        var editor = test.Editor;

        editor.Open();
        await editor.Loading;
        editor.Commit();
        editor.Open();
        await editor.Loading;
        await Assert.That(test.TagReads).IsEqualTo(1);

        editor.Reread();
        await editor.Loading;
        await Assert.That(test.TagReads).IsEqualTo(2);
    }

    [Test]
    public async Task A_list_that_cannot_be_read_offers_the_tags_seen_and_says_so()
    {
        using var test = await TestEditor.CreateAsync();
        test.Fixtures.Capture.Status = (_, uri) => uri.Contains("/_apis/wit/tags", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;

        test.Editor.Open();
        await test.Editor.Loading;

        await Assert.That(test.Editor.Choices.Select(c => c.Name)).IsEquivalentTo(["Seen one"]);
        await Assert.That(test.Editor.Choices[0].Detail).IsEqualTo("seen in the app");
        await Assert.That(test.Editor.Note).StartsWith("The project's tags could not be read, so these are the ones seen in the app");
    }

    [Test]
    public async Task A_closed_item_takes_no_tags_and_says_why()
    {
        using var test = await TestEditor.CreateAsync();
        test.Editor.Show(test.Target(["Frontend"]), "This pull request is completed.");

        await Assert.That(test.Editor.CanEdit).IsFalse();
        await Assert.That(test.Editor.Open()).IsFalse();
        await Assert.That(test.Editor.Chips.Single().CanRemove).IsFalse();
        await Assert.That(test.Pipeline.LastResult!.Message).IsEqualTo("This pull request is completed.");
    }

    [Test]
    public async Task Closing_the_list_in_any_other_way_sends_nothing()
    {
        using var test = await TestEditor.CreateAsync();
        var editor = test.Editor;
        editor.Open("Export");
        await editor.Loading;
        editor.Activate();

        editor.IsPickerOpen = false;
        await editor.Sending;

        await Assert.That(test.Fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task An_item_that_closes_while_the_list_is_open_discards_the_ticks()
    {
        using var test = await TestEditor.CreateAsync();
        var editor = test.Editor;
        editor.Open("Export");
        await editor.Loading;
        editor.Activate();

        editor.Show(test.Target(["Frontend"]), "This pull request is completed.");
        editor.Commit();
        await editor.Sending;

        await Assert.That(editor.IsPickerOpen).IsFalse();
        await Assert.That(test.Fixtures.Bodies).IsEmpty();
    }

    [Test]
    [Arguments("a;b")]
    [Arguments("a,b")]
    [Arguments(" ")]
    public async Task A_name_Azure_DevOps_refuses_is_neither_added_nor_created(string name)
    {
        using var test = await TestEditor.CreateAsync();

        await Assert.That(test.Editor.Add(name)).IsFalse();
        await Assert.That(test.Editor.Create(name)).IsFalse();
        await Assert.That(test.Fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task Adding_a_name_the_project_lacks_asks_as_for_a_new_tag()
    {
        using var test = await TestEditor.CreateAsync();

        await Assert.That(test.Editor.Add("brand-new")).IsTrue();
        var asked = await test.Pipeline.WhenConfirmingAsync();

        await Assert.That(asked.Name).IsEqualTo("create-tag");
        await Assert.That(test.Fixtures.Bodies).IsEmpty();
        test.Pipeline.Cancel();
        await test.Editor.Sending;
        await Assert.That(test.Pipeline.LastResult).IsNull();
    }

    [Test]
    public async Task Adding_a_name_of_the_project_s_takes_the_project_s_spelling()
    {
        using var test = await TestEditor.CreateAsync();

        test.Editor.Add("EXPORT");
        await test.Editor.Sending;

        await Assert.That(test.Fixtures.Bodies.Single().Body).IsEqualTo("""{"name":"Export"}""");
    }

    [Test]
    public async Task Without_the_project_s_list_no_new_tag_is_offered()
    {
        using var test = await TestEditor.CreateAsync();
        test.Fixtures.Capture.Status = (_, uri) => uri.Contains("/_apis/wit/tags", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;

        test.Editor.Open("brand-new");
        await test.Editor.Loading;

        await Assert.That(test.Editor.CreateText).IsNull();
        await Assert.That(test.Editor.Note).Contains("no new tag can be created. F5 tries again.");
    }

    [Test]
    public async Task Tags_not_read_yet_leave_the_button_there_but_off()
    {
        using var test = await TestEditor.CreateAsync();
        var unknown = test.Target([]) with { TagsUnknown = true };

        test.Editor.Show(unknown, "The work item's tags are not read yet.");

        await Assert.That(test.Editor.IsShown).IsTrue();
        await Assert.That(test.Editor.IsAddShown).IsTrue();
        await Assert.That(test.Editor.CanEdit).IsFalse();
        await Assert.That(test.Editor.AddToolTip).IsEqualTo("The work item's tags are not read yet.");
        await Assert.That(test.Editor.Open()).IsFalse();
        await Assert.That(test.Pipeline.LastResult!.Message).IsEqualTo("The work item's tags are not read yet.");
    }

    [Test]
    public async Task A_refresh_with_the_same_tags_keeps_the_chips_and_their_button_takes_the_item_as_it_is()
    {
        using var test = await TestEditor.CreateAsync();
        var chips = test.Editor.Chips;

        test.Editor.Show(test.Target(["Frontend", "Backend"]));
        await Assert.That(ReferenceEquals(chips, test.Editor.Chips)).IsTrue();

        test.Editor.Show(test.Target(["Frontend", "Backend"]) with { PriorityLabel = "Backend" });
        await Assert.That(test.Editor.Chips.Single(c => c.Name == "Backend").CanRemove).IsFalse();

        test.Editor.Show(test.Target(["Frontend", "Backend"], key: "pr:other"));
        await Assert.That(ReferenceEquals(chips, test.Editor.Chips)).IsFalse();
    }

    [Test]
    public async Task A_batch_names_the_tags_a_cancel_or_a_dead_connection_left_unsent()
    {
        using var test = await TestEditor.CreateAsync();
        var target = test.Target(["Frontend", "Backend"]);

        var run = test.Pipeline.RunEachAsync([("Export", target.Add("Export")), ("brand-new", target.Create("brand-new"))]);
        await test.Pipeline.WhenConfirmingAsync();
        test.Pipeline.Cancel();
        await run;

        await Assert.That(test.Pipeline.LastResult!.Message).IsEqualTo("Added the tag Export to !4821.\nNot sent: brand-new.");
        await Assert.That(test.Pipeline.LastResult.FollowUp!.Label).IsEqualTo("Undo Export");

        test.Fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/4821/labels", StringComparison.Ordinal);
        await test.Pipeline.RunEachAsync([("Export", target.Add("Export")), ("Experiment", target.Add("Experiment"))]);

        await Assert.That(test.Pipeline.LastResult!.Message).EndsWith("Azure DevOps could not be reached or did not accept the sign-in. Not sent: Experiment.");
        await Assert.That(test.Pipeline.LastResult.Succeeded).IsFalse();
    }

    [Test]
    public async Task A_batch_that_meets_another_action_keeps_what_it_sent_and_names_the_rest()
    {
        using var test = await TestEditor.CreateAsync();
        var target = test.Target(["Frontend", "Backend"]);
        Task<ActionOutcome>? other = null;
        var first = TagPullRequest.Add(
            test.Fixtures.Connection, test.Pr, "Export", _ => { }, () => null,
            // Another dialog opens as soon as the first is sent.
            () => other ??= test.Pipeline.RunAsync(target.Create("brand-new")));

        await test.Pipeline.RunEachAsync([("Export", first), ("Experiment", target.Add("Experiment"))]);

        await Assert.That(test.Pipeline.LastResult!.Message).IsEqualTo("Added the tag Export to !4821.\nAnother action was open. Not sent: Experiment.");
        await Assert.That(test.Pipeline.PendingUndo!.Label).IsEqualTo("Undo Export");

        test.Pipeline.Cancel();
        await other!;
        await Wait.UntilAsync(() => test.Pipeline.PendingUndo is not null);

        await Assert.That(test.Pipeline.PendingUndo!.Label).IsEqualTo("Undo Export");
    }

    [Test]
    public async Task An_undo_that_has_nothing_of_its_own_leaves_the_next_one_first_and_a_way_back_keeps_the_name()
    {
        using var test = await TestEditor.CreateAsync();
        var target = test.Target(["Frontend", "Backend"]);
        await test.Pipeline.RunEachAsync([("Export", target.Add("Export")), ("Experiment", target.Add("Experiment"))]);

        // The labels read lacks Export, so its Undo (a remove) finds it gone and offers nothing of its own.
        test.Pipeline.RunFollowUp();
        await Wait.UntilAsync(() => test.Pipeline.PendingUndo is not null);

        await Assert.That(test.Pipeline.LastResult!.FollowUp!.Label).IsEqualTo("Undo Experiment");
        await Assert.That(test.Pipeline.LastResult.MoreUndos).IsEmpty();

        // Its way back (adding Experiment again) is offered under the same name.
        test.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("/4821/labels?", StringComparison.Ordinal)
            ? body.Replace("\"Backend\"", "\"Experiment\"", StringComparison.Ordinal)
            : body;
        test.Pipeline.RunFollowUp();
        await Wait.UntilAsync(() => test.Pipeline.LastResult?.Message.StartsWith("Removed", StringComparison.Ordinal) == true
            && test.Pipeline.PendingUndo?.Label == "Undo Experiment");

        await Assert.That(test.Pipeline.PendingUndo!.Label).IsEqualTo("Undo Experiment");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_ticked_tag_an_old_list_no_longer_has_asks_before_it_is_made_again(bool old)
    {
        using var test = await TestEditor.CreateAsync();
        var editor = test.Editor;
        editor.Open("Export");
        await editor.Loading;
        editor.Activate();

        // Azure DevOps has deleted the tag since the list was read.
        test.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/wit/tags", StringComparison.Ordinal)
            ? body.Replace("\"Export\"", "\"Other\"", StringComparison.Ordinal)
            : body;
        if (old)
        {
            ProjectTags.Of(test.Fixtures.Connection).Age(TimeSpan.FromMinutes(6));
        }

        editor.Commit();
        if (!old)
        {
            await editor.Sending;
            await Assert.That(test.Fixtures.Bodies.Single().Body).IsEqualTo("""{"name":"Export"}""");
            return;
        }

        var asked = await test.Pipeline.WhenConfirmingAsync();
        await Assert.That(asked.Name).IsEqualTo("create-tag");
        await Assert.That(test.Fixtures.Bodies).IsEmpty();
        test.Pipeline.Cancel();
        await editor.Sending;
    }

    [Test]
    public async Task Tags_unread_for_a_moment_keep_the_list_open_and_a_closed_item_does_not()
    {
        using var test = await TestEditor.CreateAsync();
        var editor = test.Editor;
        editor.Open("Export");
        await editor.Loading;
        editor.Activate();

        editor.Show(test.Target([]) with { TagsUnknown = true }, "The pull request's tags are not read yet.");
        await Assert.That(editor.IsPickerOpen).IsTrue();
        editor.Commit();
        await editor.Sending;

        await Assert.That(test.Fixtures.Bodies.Single().Body).IsEqualTo("""{"name":"Export"}""");
    }

    [Test]
    public async Task A_batch_that_is_busy_at_once_keeps_the_earlier_undo()
    {
        using var test = await TestEditor.CreateAsync();
        var target = test.Target(["Frontend", "Backend"]);
        await test.Pipeline.RunEachAsync([("Export", target.Add("Export"))]);
        var undo = test.Pipeline.PendingUndo!;
        var other = test.Pipeline.RunAsync(target.Create("brand-new"));
        await test.Pipeline.WhenConfirmingAsync();
        test.Pipeline.RunUndo(undo);

        await test.Pipeline.RunEachAsync([("Experiment", target.Add("Experiment"))]);

        await Assert.That(test.Pipeline.LastResult!.Message).IsEqualTo("Another action was open. Not sent: Experiment.");
        await Assert.That(test.Pipeline.PendingUndo).IsEqualTo(undo);
        test.Pipeline.Cancel();
        await other;
    }

    private sealed class TestEditor : IDisposable
    {
        private TestEditor(DefaultFixtures fixtures, PullRequestSnapshot pr)
        {
            Fixtures = fixtures;
            Pr = pr;
            Editor = new TagEditor(Pipeline, () => fixtures.Connection);
        }

        public DefaultFixtures Fixtures { get; }

        public PullRequestSnapshot Pr { get; }

        public ActionPipeline Pipeline { get; } = new();

        public TagEditor Editor { get; }

        public int TagReads => Fixtures.Capture.Sent.Count(s => s.Uri.Contains("/_apis/wit/tags", StringComparison.Ordinal));

        public static async Task<TestEditor> CreateAsync(IReadOnlyList<string>? tags = null)
        {
            var fixtures = new DefaultFixtures();
            var pr = (await LoadPullRequests.AllActiveAsync(fixtures.Connection, null, CancellationToken.None)).Items.Single(p => p.Id == 4821);
            var test = new TestEditor(fixtures, pr);
            test.Editor.Show(test.Target(tags ?? ["Frontend", "Backend"]));
            return test;
        }

        public TagTarget Target(IReadOnlyList<string> tags, string key = "pr:4821") => new()
        {
            Key = key,
            Words = "!4821",
            Noun = "pull request",
            Tags = tags,
            Seen = () => ["Seen one", "Frontend"],
            PriorityLabel = "express",
            Add = tag => TagPullRequest.Add(Fixtures.Connection, Pr, tag, _ => { }, () => null, null),
            Remove = tag => TagPullRequest.Remove(Fixtures.Connection, Pr, tag, _ => { }, () => null, null),
            Create = tag => TagPullRequest.Create(Fixtures.Connection, Pr, tag, _ => { }, () => null, null),
        };

        public void Dispose() => Fixtures.Dispose();
    }
}
