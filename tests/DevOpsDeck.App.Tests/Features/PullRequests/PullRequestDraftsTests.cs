using System.Net;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Draft comments on !4821 of the default fixtures: written, edited, discarded and published, one and several, with each
/// way Azure DevOps can answer. Two things must never happen: a text is lost, or a comment is sent twice or unasked.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PullRequestDraftsTests
{
    private const string RetryBudget = "/src/Export/RetryBudget.cs";

    private sealed record Opened(DefaultFixtures Fixtures, TestServices Test, PullRequestPanel Panel) : IDisposable
    {
        public PullRequestDetailViewModel Detail => Panel.Detail;

        public PullRequestDrafts Drafts => Panel.Detail.Comments.Drafts;

        public ActionPipeline Actions => Test.Services.Actions;

        public ConnectionDrafts Store => Test.Services.CommentDrafts.For(Fixtures.Connection.CacheKey);

        /// <summary>The comments sent, in order.</summary>
        public IReadOnlyList<(string Method, string Uri)> Sent =>
            [.. Fixtures.Capture.Sent.Where(s => s.Method == "POST" && s.Uri.Contains("/threads", StringComparison.Ordinal))];

        /// <summary>What the disk has, read as the next start of the app reads it.</summary>
        public IReadOnlyList<CommentDraft> AfterRestart() =>
            new CommentDraftStore(Test.Services.Paths.DraftsDirectory, Test.Time, new MemoryLog()).For(Fixtures.Connection.CacheKey).All;

        public async Task SettleAsync()
        {
            await Detail.AllLoaded;
            await Drafts.Check.Loaded;
        }

        public void Dispose()
        {
            Panel.Dispose();
            Test.Dispose();
            Fixtures.Dispose();
        }
    }

    private static async Task<Opened> OpenAsync(string? file = null)
    {
        var fixtures = new DefaultFixtures();
        var test = fixtures.Services();
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        if (file is not null)
        {
            await Assert.That(panel.Detail.StartAction("open-file:" + file)).IsTrue();
            await panel.Detail.AllLoaded;
        }

        return new Opened(fixtures, test, panel);
    }

    private static async Task WriteAsync(Opened open, string action, string text)
    {
        open.Detail.StartAction(action);
        open.Actions.Comment = text;
        open.Actions.Drafting.Save();
        await open.Actions.LastRun;
    }

    private static CommentDraft Draft(Opened open, CommentDraftKind kind, string text, int? thread = null) => new()
    {
        Id = Guid.NewGuid(),
        AuthorId = open.Fixtures.Connection.UserId,
        Project = open.Fixtures.Connection.Project,
        RepositoryId = open.Detail.Selected!.Snapshot!.RepositoryId,
        PullRequestId = 4821,
        Kind = kind,
        ThreadId = thread,
        ThreadName = thread is null ? null : "Noor Sample's thread",
        Text = text,
        SavedAt = open.Test.Time.GetUtcNow(),
    };

    private static void SaveThree(Opened open)
    {
        open.Store.Save(Draft(open, CommentDraftKind.New, "First"));
        open.Store.Save(Draft(open, CommentDraftKind.Reply, "Second", 2));
        open.Store.Save(Draft(open, CommentDraftKind.New, "Third"));
    }

    // The threads read have these comments of the user's own too, each a new thread, written now.
    private static void ShowComments(Opened open, Func<IReadOnlyList<(int Thread, string Text)>> comments) => open.Fixtures.Capture.MapBody = (uri, body) =>
    {
        if (!uri.Contains("/pullRequests/4821/threads", StringComparison.OrdinalIgnoreCase) || JsonNode.Parse(body)!["value"] is not JsonArray value)
        {
            return body;
        }

        foreach (var (thread, text) in comments())
        {
            var at = open.Test.Time.GetUtcNow().ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            value.Add(JsonNode.Parse($$$"""
                {"id":{{{thread}}},"status":"active","publishedDate":"{{{at}}}","lastUpdatedDate":"{{{at}}}",
                 "comments":[{"id":1,"parentCommentId":0,"content":"{{{text}}}","commentType":"text","publishedDate":"{{{at}}}",
                 "author":{"id":"5a3c1e00-0000-4000-8000-000000000001","displayName":"Alex Example"}}]}
                """));
        }

        return value.Parent!.ToJsonString();
    };

    private static bool IsComment(string method, string uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal);

    private static async Task RefreshAsync(Opened open)
    {
        await open.Test.Sync.RefreshedAsync(open.Panel.Refresh);
        await open.SettleAsync();
    }

    private static async Task PublishAsync(Opened open)
    {
        await Assert.That(open.Detail.StartAction("publish-drafts")).IsTrue();
        await Assert.That(open.Actions.CanConfirm).IsTrue();
        open.Actions.Confirm();
        await open.Actions.LastRun;
        await open.SettleAsync();
    }

    [Test]
    public async Task Saving_sends_nothing_and_shows_the_draft_beside_the_threads_without_counting_as_one()
    {
        using var open = await OpenAsync();
        var requests = open.Fixtures.Capture.Sent.Count;
        var (unresolved, count) = (open.Detail.Comments.UnresolvedThreads.Count, open.Detail.Comments.ResolvedThreads.Count);

        await WriteAsync(open, "new-comment", "Can we name the budget?");

        await Assert.That(open.Actions.IsConfirming).IsFalse();
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Saved as a draft. Only you see it, in this app on this computer.");
        await Assert.That(open.Fixtures.Capture.Sent.Count).IsEqualTo(requests);
        await Assert.That(open.Drafts.TabText).IsEqualTo("1 draft");
        await Assert.That(open.Drafts.Cards.Single().Heading).IsEqualTo("Draft on the pull request");
        await Assert.That(open.Drafts.Cards.Single().SavedText).StartsWith("saved ");
        await Assert.That((open.Detail.Comments.UnresolvedThreads.Count, open.Detail.Comments.ResolvedThreads.Count)).IsEqualTo((unresolved, count));
        await Assert.That(open.Detail.Selected!.DraftCount).IsEqualTo(1);
        await Assert.That(open.AfterRestart().Single().Text).IsEqualTo("Can we name the budget?");
    }

    [Test]
    public async Task A_draft_reply_is_in_its_thread_and_a_draft_on_a_line_in_the_diff()
    {
        using var open = await OpenAsync(RetryBudget);
        await Assert.That(open.Detail.StartAction("line:42")).IsTrue();
        await WriteAsync(open, "comment-on-line", "Why ten?");
        open.Detail.ShowTab(PullRequestTab.Comments);
        open.Detail.Comments.SelectThread(open.Detail.Comments.UnresolvedThreads.Single(t => t.Id == 2));
        await WriteAsync(open, "reply", "Done in the next push.");

        var line = open.Drafts.All.Single(d => d.Draft.Kind == CommentDraftKind.Line);
        await Assert.That(line.Heading).IsEqualTo("Draft on RetryBudget.cs, line 42");
        await Assert.That(line.Draft.Lines!.SecondIteration).IsEqualTo(3);
        await Assert.That(line.Draft.Lines.Text).IsNotNull();
        await Assert.That(open.Detail.FileDiff.Annotations!.Count(a => ReferenceEquals(a.Content, line))).IsEqualTo(1);
        await Assert.That(open.Detail.Comments.UnresolvedThreads.Single(t => t.Id == 2).Drafts.Single().Text).IsEqualTo("Done in the next push.");
        await Assert.That(open.Drafts.Cards.Single()).IsSameReferenceAs(line);
        await Assert.That(open.Sent).IsEmpty();
    }

    [Test]
    public async Task Editing_changes_the_draft_and_cancelling_leaves_it()
    {
        using var open = await OpenAsync();
        await WriteAsync(open, "new-comment", "One");
        var row = open.Drafts.All.Single();

        row.EditCommand.Execute(null);
        await Assert.That(open.Actions.Comment).IsEqualTo("One");
        await Assert.That(open.Actions.Drafting.IsOffered).IsFalse();
        open.Actions.Comment = "Two";
        open.Actions.Cancel();
        await open.Actions.LastRun;
        await Assert.That(open.Store.All.Single().Text).IsEqualTo("One");

        row.EditCommand.Execute(null);
        open.Actions.Comment = "Two";
        open.Actions.Confirm();
        await open.Actions.LastRun;
        await Assert.That(open.AfterRestart().Single().Text).IsEqualTo("Two");
        await Assert.That(open.Drafts.All.Single()).IsSameReferenceAs(row);
        await Assert.That(open.Sent).IsEmpty();
    }

    [Test]
    public async Task Discard_has_undo_and_discard_all_asks()
    {
        using var open = await OpenAsync();
        SaveThree(open);

        open.Drafts.All[0].DiscardCommand.Execute(null);
        await Assert.That(open.Store.All.Count).IsEqualTo(2);
        open.Actions.PendingUndo!.Run();
        await Assert.That(open.AfterRestart().Select(d => d.Text).Order()).IsEquivalentTo(["First", "Second", "Third"]);

        open.Drafts.DiscardAllCommand.Execute(null);
        await Assert.That(open.Actions.PendingTitle).IsEqualTo("Discard 3 drafts on !4821?");
        open.Actions.Cancel();
        await open.Actions.LastRun;
        await Assert.That(open.Store.All.Count).IsEqualTo(3);
        open.Drafts.DiscardAllCommand.Execute(null);
        open.Actions.Confirm();
        await open.Actions.LastRun;
        await Assert.That(open.AfterRestart()).IsEmpty();
        await Assert.That(open.Drafts.HasDrafts).IsFalse();
        await Assert.That(open.Sent).IsEmpty();
    }

    [Test]
    public async Task Publishing_asks_with_every_text_and_sends_the_ticked_ones_in_order()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        open.Detail.StartAction("publish-drafts");
        var form = (PublishDraftsForm)open.Actions.Pending!.Form!;

        await Assert.That(open.Actions.PendingTitle).IsEqualTo("Publish 3 comments on !4821?");
        await Assert.That(open.Actions.PendingConfirmText).IsEqualTo("Publish 3");
        await Assert.That(form.Choices.Select(c => c.Where + ": " + c.Text)).IsEquivalentTo(
            ["New comment on the pull request: First", "Reply to Noor Sample's thread: Second", "New comment on the pull request: Third"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(open.Sent).IsEmpty();

        form.Choices[0].IsTicked = false;
        await Assert.That(open.Actions.PendingConfirmText).IsEqualTo("Publish 2");
        await Assert.That(open.Actions.PendingDetails).DoesNotContain("First");
        open.Actions.Confirm();
        await open.Actions.LastRun;

        await Assert.That(open.Sent.Select(s => s.Uri.Contains("/threads/2/comments", StringComparison.Ordinal))).IsEquivalentTo([true, false], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Published 2 comments on !4821.");
        await Assert.That(open.AfterRestart().Single().Text).IsEqualTo("First");
        await Assert.That(open.AfterRestart().Single().State).IsEqualTo(CommentDraftState.Kept);
    }

    [Test]
    public async Task Nothing_ticked_cannot_be_published()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        open.Detail.StartAction("publish-drafts");
        foreach (var choice in ((PublishDraftsForm)open.Actions.Pending!.Form!).Choices)
        {
            choice.IsTicked = false;
        }

        await Assert.That(open.Actions.CanConfirm).IsFalse();
        open.Actions.Cancel();
        await open.Actions.LastRun;
        await Assert.That(open.Sent).IsEmpty();
        await Assert.That(open.Store.All.Count).IsEqualTo(3);
    }

    [Test]
    public async Task The_mark_is_on_disk_before_the_request_goes_out_so_an_app_closed_in_between_never_sends_it_again()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Only one"));
        var sending = new TaskCompletionSource();
        var answer = new TaskCompletionSource();
        IReadOnlyList<CommentDraft> onDisk = [];
        open.Fixtures.Capture.Hold = uri =>
        {
            // The comment itself, not the read of the threads before it.
            if (sending.Task.IsCompleted || open.Sent.Count == 0)
            {
                return Task.CompletedTask;
            }

            onDisk = open.AfterRestart();
            sending.SetResult();
            return answer.Task;
        };

        open.Detail.StartAction("publish-drafts");
        open.Actions.Confirm();
        await sending.Task;

        // As the next start of the app would find it: not a draft that can be sent, and its text is there.
        await Assert.That(onDisk.Single().State).IsEqualTo(CommentDraftState.Unknown);
        await Assert.That(onDisk.Single().Text).IsEqualTo("Only one");
        await Assert.That(open.Drafts.All.Single().CanPublish).IsFalse();
        await Assert.That(open.Drafts.All.Single().CanDiscard).IsFalse();

        answer.SetResult();
        await open.Actions.LastRun;
        await Assert.That(open.AfterRestart()).IsEmpty();
        await Assert.That(open.Sent.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_refused_comment_is_a_draft_again_with_the_reason_and_the_others_go_on()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        open.Fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("/threads/2/comments", StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;

        await PublishAsync(open);

        await Assert.That(open.Sent.Count).IsEqualTo(3);
        await Assert.That(open.Drafts.Result!.Title).IsEqualTo("2 published, 1 is still a draft");
        await Assert.That(open.Drafts.Result.Reason).StartsWith("Azure DevOps did not take the reply to Noor Sample's thread");
        var left = open.AfterRestart().Single();
        await Assert.That((left.Text, left.State)).IsEqualTo(("Second", CommentDraftState.Kept));
        await Assert.That(left.Refusal).IsNotNull();
        await Assert.That(open.Drafts.All.Single().CanPublish).IsTrue();
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized, 1)]
    [Arguments(HttpStatusCode.Forbidden, 1)]
    // Throttled: rejected before it is read, so the client may ask again (the first comment only).
    [Arguments(HttpStatusCode.TooManyRequests, 4)]
    public async Task A_refusal_of_everything_stops_the_rest(HttpStatusCode status, int requests)
    {
        using var open = await OpenAsync();
        SaveThree(open);
        open.Fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal) ? status : null;

        await PublishAsync(open);

        await Assert.That(open.Sent.Count).IsEqualTo(requests);
        await Assert.That(open.Fixtures.Bodies.All(b => b.Body.Contains("First", StringComparison.Ordinal))).IsTrue();
        await Assert.That(open.Drafts.Result!.Title).IsEqualTo("Nothing published, 3 are still drafts");
        await Assert.That(open.AfterRestart().Select(d => d.State).Distinct()).IsEquivalentTo([CommentDraftState.Kept]);
        await Assert.That(open.AfterRestart().Count).IsEqualTo(3);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task No_clear_answer_stops_the_rest_and_is_never_sent_again_by_the_app(bool network)
    {
        using var open = await OpenAsync();
        SaveThree(open);
        bool Is(string method, string uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal);
        open.Fixtures.Capture.NoAnswer = (method, uri) => network && Is(method, uri);
        open.Fixtures.Capture.Status = (method, uri) => !network && Is(method, uri) ? HttpStatusCode.BadGateway : null;

        await PublishAsync(open);

        await Assert.That(open.Sent.Count).IsEqualTo(1);
        await Assert.That(open.Drafts.Result!.Title).StartsWith("1 is not known to have arrived");
        var row = open.Drafts.All[0];
        await Assert.That(row.IsUnknown).IsTrue();
        await Assert.That(row.Note).Contains("It was not among the comments read at");
        await Assert.That(row.CanPublish).IsFalse();

        // Publishing again sends only the two that never went out.
        open.Fixtures.Capture.NoAnswer = null;
        open.Fixtures.Capture.Status = null;
        await PublishAsync(open);
        await Assert.That(open.Sent.Count).IsEqualTo(3);
        await Assert.That(open.AfterRestart().Single().State).IsEqualTo(CommentDraftState.Unknown);

        // The user says that it did not arrive: a draft again, which is sent only when they publish it.
        await open.Drafts.All.Single().KeepAsDraftCommand.ExecuteAsync(null);
        await Assert.That(open.Drafts.All.Single().CanPublish).IsTrue();
        await Assert.That(open.Sent.Count).IsEqualTo(3);
    }

    [Test]
    public async Task One_that_arrived_without_an_answer_is_found_among_the_comments()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Did it arrive?"));
        open.Fixtures.Capture.NoAnswer = (method, uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal);
        ShowComments(open, () => open.Sent.Count == 0 ? [] : [(990, "Did it arrive?")]);

        await PublishAsync(open);

        var row = open.Drafts.All.Single();
        await Assert.That(row.Note).StartsWith("It was sent, and it arrived");
        await Assert.That(row.DiscardText).IsEqualTo("Remove the draft");
        await Assert.That(row.CanKeepAsDraft).IsFalse();
        await Assert.That(row.CanPublish).IsFalse();
        await Assert.That(open.Sent.Count).IsEqualTo(1);
    }

    [Test]
    public async Task One_that_arrives_after_the_first_look_is_found_by_the_next_read()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Late"));
        var arrived = false;
        ShowComments(open, () => arrived ? [(990, "Late")] : []);
        open.Fixtures.Capture.NoAnswer = IsComment;
        await PublishAsync(open);
        var row = open.Drafts.All.Single();
        await Assert.That(row.CanKeepAsDraft).IsTrue();

        arrived = true;
        await RefreshAsync(open);

        await Assert.That(row.Note).StartsWith("It was sent, and it arrived");
        await Assert.That((row.CanKeepAsDraft, row.CanPublish)).IsEqualTo((false, false));

        // A read that does not show it (an older answer) does not take that back.
        arrived = false;
        await RefreshAsync(open);
        await Assert.That(row.CanKeepAsDraft).IsFalse();
        await Assert.That(open.Sent.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Keep_as_draft_looks_first_and_changes_nothing_when_it_is_there_or_cannot_be_read(bool readable)
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Late"));
        var arrived = false;
        ShowComments(open, () => arrived ? [(990, "Late")] : []);
        open.Fixtures.Capture.NoAnswer = IsComment;
        await PublishAsync(open);
        var row = open.Drafts.All.Single();

        arrived = true;
        open.Fixtures.Capture.NoAnswer = (_, uri) => !readable && uri.Contains("/threads", StringComparison.Ordinal);
        await row.KeepAsDraftCommand.ExecuteAsync(null);

        await Assert.That(open.AfterRestart().Single().State).IsEqualTo(CommentDraftState.Unknown);
        await Assert.That(row.CanPublish).IsFalse();
        await Assert.That(open.Actions.LastResult!.Message).StartsWith(readable ? "It arrived after all" : "Nothing changed: the comments could not be read");
    }

    [Test]
    public async Task One_kept_as_a_draft_that_arrives_after_that_is_not_sent_again()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Very late"));
        open.Store.Save(Draft(open, CommentDraftKind.New, "The other"));
        var arrived = false;
        ShowComments(open, () => arrived ? [(990, "Very late")] : []);
        open.Fixtures.Capture.NoAnswer = IsComment;
        await PublishAsync(open);
        open.Fixtures.Capture.NoAnswer = null;
        await open.Drafts.All[0].KeepAsDraftCommand.ExecuteAsync(null);
        await Assert.That(open.Drafts.All[0].CanPublish).IsTrue();

        arrived = true;
        await PublishAsync(open);

        await Assert.That(open.Sent.Count).IsEqualTo(2);
        await Assert.That(open.Fixtures.Bodies.Count(b => b.Body.Contains("Very late", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(open.AfterRestart().Single().State).IsEqualTo(CommentDraftState.Unknown);
        await Assert.That(open.Drafts.Result!.Reason).StartsWith("The new comment on the pull request was sent once before, and a comment with the same text");
        await Assert.That(open.Drafts.Result.Title).IsEqualTo("1 published, 1 is not known to have arrived");
    }

    // Publish without a clear answer, then Keep as draft while the comment is not there yet.
    private static async Task PublishUnclearAndKeepAsync(Opened open)
    {
        open.Fixtures.Capture.NoAnswer = IsComment;
        await PublishAsync(open);
        open.Fixtures.Capture.NoAnswer = null;
        await open.Drafts.All.Single().KeepAsDraftCommand.ExecuteAsync(null);
    }

    [Test]
    [Arguments(429, false)]
    [Arguments(403, false)]
    [Arguments(400, false)]
    [Arguments(400, true)]
    [Arguments(0, false)]
    [Arguments(0, true)]
    public async Task A_late_comment_is_found_after_a_retry_that_was_refused_or_unclear_too(int answer, bool edited)
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Late"));
        var arrived = false;
        ShowComments(open, () => arrived ? [(990, "Late")] : []);
        await PublishUnclearAndKeepAsync(open);
        await Assert.That(open.Sent.Count).IsEqualTo(1);
        if (edited)
        {
            open.Drafts.All.Single().EditCommand.Execute(null);
            open.Actions.Comment = "Late, and changed";
            open.Actions.Drafting.Save();
            await open.Actions.LastRun;
            await Assert.That(open.Store.All.Single().Text).IsEqualTo("Late, and changed");
        }

        // The second sending: refused, or no clear answer either. The client itself repeats after a 429.
        if (answer == 0)
        {
            await PublishUnclearAndKeepAsync(open);
        }
        else
        {
            open.Fixtures.Capture.Status = (method, uri) => IsComment(method, uri) ? (HttpStatusCode)answer : null;
            await PublishAsync(open);
            open.Fixtures.Capture.Status = null;
        }

        var row = open.Drafts.All.Single();
        await Assert.That(row.CanPublish).IsTrue();
        await Assert.That(row.Note).Contains("It was sent before without a clear answer");
        var sent = open.Sent.Count;
        if (answer != 429)
        {
            await Assert.That(sent).IsEqualTo(2);
        }

        arrived = true;
        await PublishAsync(open);

        // The first comment is there now: nothing more was sent, and the draft is one to look at, also after a restart.
        await Assert.That(open.Sent.Count).IsEqualTo(sent);
        await Assert.That(open.AfterRestart().Single().State).IsEqualTo(CommentDraftState.Unknown);
        await Assert.That(open.Drafts.Result!.Title).IsEqualTo("1 is not known to have arrived");
        await Assert.That(open.Drafts.Result.Reason).StartsWith("The new comment on the pull request was sent once before, and a comment with " + (edited ? "the text it had then" : "the same text"));
        await Assert.That(open.Drafts.All.Single().Note).Contains(edited ? "before you changed the text. A comment with that text from you is there" : "the same text from you");
    }

    [Test]
    public async Task Another_persons_drafts_are_not_shown_counted_or_published_and_stay()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Theirs") with { AuthorId = Guid.NewGuid() });
        await Assert.That(open.Drafts.HasDrafts).IsFalse();
        await Assert.That(open.Detail.Selected!.DraftCount).IsEqualTo(0);
        await Assert.That(open.Detail.StartAction("publish-drafts")).IsFalse();

        open.Store.Save(Draft(open, CommentDraftKind.New, "Mine"));
        await Assert.That(open.Detail.Selected.DraftCount).IsEqualTo(1);
        await PublishAsync(open);
        await Assert.That(open.Sent.Count).IsEqualTo(1);
        await Assert.That(open.AfterRestart().Single().Text).IsEqualTo("Theirs");

        await WriteAsync(open, "new-comment", "Written here");
        await Assert.That(open.AfterRestart().Single(d => d.Text == "Written here").AuthorId).IsEqualTo(open.Fixtures.Connection.UserId);
    }

    [Test]
    public async Task One_kept_before_it_was_known_who_is_signed_in_is_shown_and_published_only_after_it_is_saved_again()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Whose?") with { AuthorId = null });
        var row = open.Drafts.All.Single();
        await Assert.That(row.CanPublish).IsFalse();
        await Assert.That(row.Note).Contains("Edit and save it to publish it");

        row.EditCommand.Execute(null);
        open.Actions.Comment = "Mine";
        open.Actions.Drafting.Save();
        await open.Actions.LastRun;
        await Assert.That(row.CanPublish).IsTrue();
    }

    [Test]
    public async Task Nothing_is_discarded_while_drafts_are_published()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        var sending = new TaskCompletionSource();
        var answer = new TaskCompletionSource();
        open.Fixtures.Capture.Hold = _ =>
        {
            if (open.Sent.Count == 0)
            {
                return Task.CompletedTask;
            }

            sending.TrySetResult();
            return answer.Task;
        };
        open.Detail.StartAction("publish-drafts");
        open.Actions.Confirm();
        await sending.Task;

        var third = open.Drafts.All.Single(d => d.Text == "Third");
        await Assert.That((third.ShowsDiscard, third.CanDiscard, open.Drafts.CanDiscardAll)).IsEqualTo((true, false, false));
        await Assert.That(third.DiscardBlocked).IsEqualTo("Drafts are being published. You can discard when that is done.");
        third.DiscardCommand.Execute(null);
        await open.Drafts.DiscardAllCommand.ExecuteAsync(null);
        await Assert.That(open.Store.All.Any(d => d.Text == "Third")).IsTrue();

        answer.SetResult();
        await open.Actions.LastRun;
        await open.SettleAsync();
        await Assert.That(open.Sent.Count).IsEqualTo(3);
        open.Store.Save(Draft(open, CommentDraftKind.New, "After"));
        await Assert.That((open.Drafts.All.Single().CanDiscard, open.Drafts.CanDiscardAll)).IsEqualTo((true, true));
    }

    [Test]
    public async Task The_first_look_does_not_take_back_a_comment_a_later_read_has_seen()
    {
        using var open = await OpenAsync();
        var arrived = false;
        ShowComments(open, () => arrived ? [(990, "Seen")] : []);
        var asked = new TaskCompletionSource();
        var answer = new TaskCompletionSource();
        var isFirst = true;
        open.Fixtures.Capture.Hold = uri =>
        {
            if (!isFirst || !uri.Contains("/pullRequests/4821/threads", StringComparison.OrdinalIgnoreCase))
            {
                return Task.CompletedTask;
            }

            isFirst = false;
            asked.TrySetResult();
            return answer.Task;
        };
        open.Store.Save(Draft(open, CommentDraftKind.New, "Seen") with
        {
            State = CommentDraftState.Unknown,
            Sends = [new DraftSend("Seen", open.Test.Time.GetUtcNow(), CommentDraftKind.New, null, null, OnFile: false, [], KnowsOthers: true)],
        });
        await asked.Task;

        arrived = true;
        await open.Test.Sync.RefreshedAsync(open.Panel.Refresh);
        await Wait.UntilAsync(() => open.Drafts.All.Single().Note!.StartsWith("It was sent, and it arrived", StringComparison.Ordinal), "the later read sees the comment");

        // The first look's answer is from before the comment.
        arrived = false;
        answer.SetResult();
        await open.Drafts.Check.Loaded;
        await Assert.That(open.Drafts.Check.IsLoading).IsFalse();
        await Assert.That(open.Drafts.All.Single().Note).StartsWith("It was sent, and it arrived");
    }

    [Test]
    public async Task The_result_counts_the_drafts_that_are_there()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        var third = open.Store.All.Single(d => d.Text == "Third").Id;
        open.Fixtures.Capture.Hold = _ =>
        {
            // Discarded in another window, before the sending stops at the first.
            if (open.Sent.Count == 1)
            {
                open.Store.Discard(third);
            }

            return Task.CompletedTask;
        };
        open.Fixtures.Capture.Status = (method, uri) => IsComment(method, uri) ? HttpStatusCode.Forbidden : null;
        await PublishAsync(open);
        await Assert.That(open.Sent.Count).IsEqualTo(1);
        await Assert.That(open.Drafts.Result!.Title).IsEqualTo("Nothing published, 2 are still drafts");
    }

    [Test]
    public async Task Of_two_with_the_same_text_the_one_published_is_not_taken_for_the_other()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Done."));
        open.Store.Save(Draft(open, CommentDraftKind.New, "Done."));

        // Azure DevOps gives the first the fixture's answer; the second gets none, and never arrives. The answer gets an id
        // of its own: the fixture's is one the pull request already has, and the threads would then hold it twice.
        int thread = 0;
        open.Fixtures.Capture.NoAnswer = (method, uri) => IsComment(method, uri) && open.Sent.Count > 1;
        ShowComments(open, () => thread == 0 ? [] : [(thread, "Done.")]);
        var map = open.Fixtures.Capture.MapBody!;
        open.Fixtures.Capture.MapBody = (uri, body) =>
        {
            if (thread == 0 && open.Sent.Count == 1 && JsonNode.Parse(body) is JsonObject answer && answer["comments"] is JsonArray)
            {
                thread = 990;
                answer["id"] = thread;
                return answer.ToJsonString();
            }

            return map(uri, body);
        };

        await PublishAsync(open);

        // The pane reads the threads again when the list was refreshed: on a busy computer before the test is done.
        await RefreshAsync(open);

        await Assert.That(thread).IsNotEqualTo(0);
        var row = open.Drafts.All.Single();
        await Assert.That(row.Note).Contains("It was not among the comments read at");
        await Assert.That(row.DiscardText).IsEqualTo("Discard");
    }

    [Test]
    public async Task A_comment_that_was_there_before_is_not_taken_for_the_one_sent()
    {
        using var open = await OpenAsync();
        ShowComments(open, () => [(990, "Done.")]);
        open.Store.Save(Draft(open, CommentDraftKind.New, "Done."));
        open.Fixtures.Capture.NoAnswer = IsComment;
        await PublishAsync(open);
        await Assert.That(open.Drafts.All.Single().Note).Contains("It was not among the comments read at");
    }

    [Test]
    public async Task One_that_may_be_another_leaves_the_choice_to_the_user()
    {
        using var open = await OpenAsync();
        open.Fixtures.Capture.NoAnswer = IsComment;
        ShowComments(open, () => open.Sent.Count == 0 ? [] : [(990, "Typed and sent")]);
        open.Detail.StartAction("new-comment");
        open.Actions.Comment = "Typed and sent";
        open.Actions.Confirm();
        await open.Actions.LastRun;
        await open.SettleAsync();

        // What was there before a comment sent directly was not read just before it, so the app is not sure.
        var row = open.Drafts.All.Single();
        await Assert.That(row.Note).Contains("A comment with the same text from you is there, written ");
        await Assert.That(row.Note).DoesNotContain("arrived");
        await Assert.That((row.CanKeepAsDraft, row.DiscardText)).IsEqualTo((true, "Discard"));

        // Told that it is there, the user may still say that it is another: then it can be published.
        await row.KeepAsDraftCommand.ExecuteAsync(null);
        open.Fixtures.Capture.NoAnswer = null;
        await PublishAsync(open);
        await Assert.That(open.AfterRestart()).IsEmpty();
        await Assert.That(open.Sent.Count).IsEqualTo(2);
    }

    [Test]
    public async Task When_what_is_there_cannot_be_read_nothing_is_sent()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        open.Fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/threads", StringComparison.Ordinal);
        open.Detail.StartAction("publish-drafts");
        open.Actions.Confirm();
        await Assert.That(await open.Actions.LastRun).IsEqualTo(ActionOutcome.NotSent);

        await Assert.That(open.Sent).IsEmpty();
        await Assert.That(open.AfterRestart().Select(d => d.State).Distinct()).IsEquivalentTo([CommentDraftState.Kept]);
        await Assert.That(open.Actions.LastResult!.Message).StartsWith("Nothing was sent: the comments that are there could not be read first.");
    }

    [Test]
    public async Task The_result_names_the_one_not_known_to_have_arrived_and_not_the_refused_one()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        open.Fixtures.Capture.Status = (method, uri) => IsComment(method, uri) ? open.Sent.Count == 1 ? HttpStatusCode.NotFound : HttpStatusCode.BadGateway : null;

        await PublishAsync(open);

        await Assert.That(open.Drafts.Result!.Title).IsEqualTo("1 is not known to have arrived, 2 drafts not sent or not taken");
        await Assert.That(open.Drafts.Result.Reason).IsEqualTo(
            "It is not known whether the reply to Noor Sample's thread arrived: Azure DevOps gave no clear answer. Another was not taken: its card says why.");
        await Assert.That(open.Drafts.Result.DraftId).IsEqualTo(open.Store.All.Single(d => d.Text == "Second").Id);
        await Assert.That(open.Store.All.Single(d => d.Text == "First").Refusal).IsNotNull();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task One_discarded_or_changed_while_the_others_are_sent_is_skipped_alone(bool discarded)
    {
        using var open = await OpenAsync();
        SaveThree(open);
        var second = open.Store.All.Single(d => d.Text == "Second");
        open.Fixtures.Capture.Hold = _ =>
        {
            if (open.Sent.Count == 1 && open.Store.Find(second.Id) is { Text: "Second" })
            {
                if (discarded)
                {
                    open.Store.Discard(second.Id);
                }
                else
                {
                    open.Store.Save(second with { Text = "Second, changed" });
                }
            }

            return Task.CompletedTask;
        };

        await PublishAsync(open);

        await Assert.That(open.Sent.Count).IsEqualTo(2);
        await Assert.That(open.AfterRestart().Select(d => d.Text)).IsEquivalentTo(discarded ? Array.Empty<string>() : ["Second, changed"]);
        await Assert.That(open.Actions.LastResult!.Message).StartsWith(discarded
            ? "Published 2 comments on !4821. 1 draft discarded meanwhile was not sent."
            : "2 published, 1 is still a draft. The draft changed after the dialog opened");
    }

    [Test]
    public async Task Undo_of_a_discard_brings_it_back_after_the_pane_is_closed_and_says_when_it_cannot()
    {
        using var open = await OpenAsync();
        var tab = new PullRequestItemTab(4821, open.Fixtures.Connection, open.Test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "The only copy"));
        tab.Detail.Comments.Drafts.All.Single().DiscardCommand.Execute(null);
        await Assert.That(open.Store.All).IsEmpty();
        tab.Dispose();

        // The disk does not take it: said, though the pane is gone.
        var folder = open.Test.Services.Paths.DraftsDirectory;
        Directory.Delete(folder, recursive: true);
        File.WriteAllText(folder, "a file where the folder should be");
        var undo = open.Actions.PendingUndo!;
        undo.Run();
        await Assert.That(open.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(open.Actions.LastResult.Message).Contains("could not be saved");

        File.Delete(folder);
        undo.Run();
        await Assert.That(open.AfterRestart().Single().Text).IsEqualTo("The only copy");
    }

    private static DraftRow Written(Opened open, string text)
    {
        open.Store.Save(Draft(open, CommentDraftKind.New, text));
        return open.Drafts.All.Single(d => d.Text == text);
    }

    private static ActionFollowUp UndoOf(Opened open, string text) =>
        open.Actions.PendingUndos.Single(u => u.Done == $"discard “{text}”");

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Undo_of_a_discard_stays_beside_the_result_of_another_write(bool sent)
    {
        using var open = await OpenAsync();
        var sending = new TaskCompletionSource();
        var answer = new TaskCompletionSource();
        open.Fixtures.Capture.Hold = _ =>
        {
            if (open.Sent.Count == 0)
            {
                return Task.CompletedTask;
            }

            sending.TrySetResult();
            return answer.Task;
        };
        open.Fixtures.Capture.Status = (method, uri) => !sent && IsComment(method, uri) ? HttpStatusCode.Forbidden : null;
        var row = Written(open, "Discarded meanwhile");
        open.Detail.StartAction("new-comment");
        open.Actions.Comment = "Sent directly";
        open.Actions.Confirm();
        await sending.Task;
        row.DiscardCommand.Execute(null);
        await Assert.That(open.Actions.LastResult!.FollowUp!.Label).IsEqualTo("Undo");

        answer.SetResult();
        await open.Actions.LastRun;
        await open.SettleAsync();

        await Assert.That(open.Actions.LastResult!.Succeeded).IsEqualTo(sent);
        var undo = open.Actions.LastResult.MoreUndos.Single();
        await Assert.That(undo.Label).IsEqualTo("Undo discard “Discarded meanwhile”");

        // A dialog cancelled says nothing itself: the Undo is offered again after it.
        open.Detail.StartAction("new-comment");
        open.Actions.Cancel();
        await open.Actions.LastRun;
        open.Actions.RunUndo(UndoOf(open, "Discarded meanwhile"));
        await Assert.That(open.AfterRestart().Any(d => d.Text == "Discarded meanwhile")).IsTrue();
        await Assert.That(open.Actions.PendingUndos).IsEmpty();
    }

    [Test]
    public async Task Undo_of_a_discard_can_be_tried_again_after_it_failed()
    {
        using var open = await OpenAsync();
        Written(open, "The only copy").DiscardCommand.Execute(null);
        var folder = open.Test.Services.Paths.DraftsDirectory;
        Directory.Delete(folder, recursive: true);
        File.WriteAllText(folder, "a file where the folder should be");

        open.Actions.RunFollowUp();
        await Assert.That(open.Actions.LastResult!.Message).Contains("could not be saved");
        await Assert.That(open.Actions.PendingUndos.Count).IsEqualTo(1);

        File.Delete(folder);
        open.Actions.RunUndo(UndoOf(open, "The only copy"));
        await Assert.That(open.AfterRestart().Single().Text).IsEqualTo("The only copy");
        await Assert.That(open.Actions.PendingUndos).IsEmpty();
    }

    [Test]
    public async Task Undo_of_a_discard_works_after_the_project_or_profile_changed_and_a_direct_writes_does_not()
    {
        using var open = await OpenAsync();
        Written(open, "Kept through a change").DiscardCommand.Execute(null);
        var ran = false;
        open.Actions.ReportLocal("Something else.", () => ran = true);
        var other = open.Actions.PendingUndo!;
        await Assert.That(open.Actions.PendingUndos.Count).IsEqualTo(2);

        // What the window does when the connection or the profile changes.
        open.Actions.ForgetUndo();
        await Assert.That(open.Actions.PendingUndos.Count).IsEqualTo(1);
        other.Run();
        await Assert.That(ran).IsFalse();
        await Assert.That(open.Actions.LastResult!.Message).StartsWith("Undo is no longer possible");

        open.Actions.RunUndo(UndoOf(open, "Kept through a change"));
        await Assert.That(open.AfterRestart().Single().Text).IsEqualTo("Kept through a change");
    }

    [Test]
    public async Task Each_of_several_discards_can_be_undone()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        foreach (var text in new[] { "First", "Second", "Third" })
        {
            open.Drafts.All.Single(d => d.Text == text).DiscardCommand.Execute(null);
        }

        await Assert.That(string.Join("|", open.Actions.PendingUndos.Select(u => u.Label))).IsEqualTo("Undo|Undo discard “Second”|Undo discard “First”");
        open.Actions.RunUndo(UndoOf(open, "First"));
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Draft discarded.");
        open.Actions.RunUndo(UndoOf(open, "Second"));
        open.Actions.RunUndo(UndoOf(open, "Third"));
        await Assert.That(open.AfterRestart().Select(d => d.Text)).IsEquivalentTo(["First", "Second", "Third"]);
        await Assert.That(open.Actions.LastResult).IsNull();

        // Dismissed, or all deleted by Disconnect: not offered again.
        open.Drafts.All[0].DiscardCommand.Execute(null);
        open.Actions.DismissResult();
        open.Actions.ReportFailure("Something else.");
        await Assert.That(open.Actions.PendingUndos).IsEmpty();
        open.Drafts.All[0].DiscardCommand.Execute(null);
        open.Store.DeleteAll();
        open.Actions.ReportFailure("Something else.");
        await Assert.That(open.Actions.PendingUndos).IsEmpty();
    }

    [Test]
    public async Task A_reply_to_a_resolved_thread_says_that_it_is_resolved_and_can_be_published()
    {
        using var open = await OpenAsync();
        var resolved = open.Detail.Comments.ResolvedThreads.First().Id;
        open.Store.Save(Draft(open, CommentDraftKind.Reply, "Still true", resolved));

        var row = open.Drafts.All.Single();
        await Assert.That(row.Note).IsEqualTo("The thread is resolved. A reply leaves it resolved.");
        await Assert.That((row.CanPublish, row.IsNoteFailure)).IsEqualTo((true, false));
        open.Detail.StartAction("publish-drafts");
        await Assert.That(((PublishDraftsForm)open.Actions.Pending!.Form!).Choices.Single().Where).IsEqualTo("Reply to Noor Sample's thread (resolved, and stays so)");
        open.Actions.Cancel();
        await open.Actions.LastRun;
    }

    [Test]
    public async Task A_diff_read_later_brings_the_count_to_publish_up_to_date()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Whole"));
        open.Store.Save(Draft(open, CommentDraftKind.Line, "This line") with
        {
            Lines = new DraftLines(RetryBudget, IsLeft: false, 42, 1, 42, 10, 2, 1, 2, "a line that is not there any more", IsUnique: true),
        });
        await Assert.That(open.Drafts.PublishText).IsEqualTo("Publish 2…");
        var told = 0;
        open.Drafts.PropertyChanged += (_, _) => told = open.Drafts.PublishText == "Publish 1…" ? told + 1 : told;

        open.Detail.StartAction("open-file:" + RetryBudget);
        await open.Detail.AllLoaded;

        await Assert.That(told).IsGreaterThan(0);
        await Assert.That(open.Detail.Top.More.Select(m => m.Text)).Contains("Publish my drafts (1)…");
    }

    [Test]
    public async Task A_comment_sent_directly_that_fails_keeps_its_text()
    {
        using var open = await OpenAsync();
        foreach (var (status, state) in new[] { (HttpStatusCode.Forbidden, CommentDraftState.Kept), (HttpStatusCode.BadGateway, CommentDraftState.Unknown) })
        {
            open.Fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal) ? status : null;
            open.Detail.StartAction("new-comment");
            open.Actions.Comment = $"Long text {status}";
            open.Actions.Confirm();
            await Assert.That(await open.Actions.LastRun).IsEqualTo(ActionOutcome.Failed);
            await open.SettleAsync();

            await Assert.That(open.Actions.LastResult!.Message).EndsWith("Your text is kept as a draft.");
            await Assert.That(open.AfterRestart().Single(d => d.Text == $"Long text {status}").State).IsEqualTo(state);
        }

        await Assert.That(open.Sent.Count).IsEqualTo(2);
    }

    [Test]
    public async Task When_the_disk_does_not_take_it_the_dialog_stays_with_the_text_and_nothing_is_sent()
    {
        using var open = await OpenAsync();
        File.WriteAllText(open.Test.Services.Paths.DraftsDirectory, "a file where the folder should be");

        open.Detail.StartAction("new-comment");
        open.Actions.Comment = "Do not lose me";
        open.Actions.Drafting.Save();

        await Assert.That(open.Actions.IsConfirming).IsTrue();
        await Assert.That(open.Actions.Comment).IsEqualTo("Do not lose me");
        await Assert.That(open.Actions.PendingWarning).IsNotNull();
        await Assert.That(open.Sent).IsEmpty();
        open.Actions.Cancel();
    }

    [Test]
    public async Task A_draft_changed_while_the_dialog_is_open_is_not_sent()
    {
        using var open = await OpenAsync();
        var draft = Draft(open, CommentDraftKind.New, "As shown");
        open.Store.Save(draft);
        open.Detail.StartAction("publish-drafts");
        open.Store.Save(draft with { Text = "Changed" });
        open.Actions.Confirm();
        await open.Actions.LastRun;

        await Assert.That(open.Sent).IsEmpty();
        await Assert.That(open.AfterRestart().Single().Text).IsEqualTo("Changed");
    }

    [Test]
    public async Task A_reply_whose_thread_is_gone_says_so_and_can_become_a_new_comment()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.Reply, "To nobody", 4711));

        var row = open.Drafts.Cards.Single();
        await Assert.That(row.Note).IsEqualTo("The thread it replies to is gone.");
        await Assert.That(row.CanPublish).IsFalse();
        await Assert.That(open.Detail.StartAction("publish-drafts")).IsFalse();
        row.MakeNewCommand.Execute(null);
        await Assert.That(open.Drafts.Cards.Single().Heading).IsEqualTo("Draft on the pull request");
        await Assert.That(open.Drafts.Cards.Single().CanPublish).IsTrue();
        await Assert.That(open.Sent).IsEmpty();
    }

    [Test]
    public async Task A_line_changed_since_is_published_on_the_file()
    {
        using var open = await OpenAsync(RetryBudget);
        open.Store.Save(Draft(open, CommentDraftKind.Line, "This line") with
        {
            Lines = new DraftLines(RetryBudget, IsLeft: false, 42, 1, 42, 10, 2, 1, 2, "a line that is not there any more"),
        });

        var row = open.Drafts.All.Single();
        await Assert.That(row.Heading).IsEqualTo("Draft on RetryBudget.cs, line 42 in an earlier version");
        await Assert.That(row.Note).IsEqualTo("This line changed in a newer push.");
        await Assert.That((row.CanPublish, row.CanPublishOnFile)).IsEqualTo((false, true));
        row.PublishOnFileCommand.Execute(null);
        open.Actions.Confirm();
        await open.Actions.LastRun;

        var body = open.Fixtures.Bodies.Single().Body;
        await Assert.That(body).Contains(RetryBudget);
        await Assert.That(body).DoesNotContain("FileStart");
        await Assert.That(open.AfterRestart()).IsEmpty();
    }

    [Test]
    public async Task Show_in_diff_opens_the_file_at_the_line()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.Line, "Here") with { Lines = new DraftLines(RetryBudget, IsLeft: false, 28, 1, 28, 5, 2, 1, 3, null) });
        open.Drafts.All.Single().ShowLineCommand.Execute(null);
        await open.Detail.AllLoaded;

        await Assert.That(open.Detail.IsDiffOpen).IsTrue();
        await Assert.That(open.Detail.FileDiff.CommentAnchor!.StartLine).IsEqualTo(28);
    }

    [Test]
    public async Task A_vote_names_the_drafts_and_publishes_none()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        open.Detail.StartAction("wait");
        var offer = open.Actions.Pending!.Offer!;
        await Assert.That(offer.Heading).IsEqualTo("You have 3 drafts that nobody sees yet");
        await Assert.That(offer.Line).EndsWith("does not publish them");

        await offer.Run();
        await open.Actions.LastRun;
        await Assert.That(open.Actions.IsConfirming).IsFalse();
        await Assert.That(open.Detail.Tab).IsEqualTo(PullRequestTab.Comments);
        await Assert.That(open.Sent).IsEmpty();
        await Assert.That(open.Store.All.Count).IsEqualTo(3);
    }

    [Test]
    public async Task Drafts_of_another_pull_request_and_repository_are_not_shown()
    {
        using var open = await OpenAsync();
        open.Store.Save(Draft(open, CommentDraftKind.New, "Other") with { PullRequestId = 4809 });
        open.Store.Save(Draft(open, CommentDraftKind.New, "Elsewhere") with { RepositoryId = Guid.NewGuid() });

        await Assert.That(open.Drafts.HasDrafts).IsFalse();
        await Assert.That(open.Detail.Selected!.DraftCount).IsEqualTo(0);
        await Assert.That(open.Detail.StartAction("publish-drafts")).IsFalse();
    }

    [Test]
    public async Task The_log_has_no_text_file_or_name()
    {
        using var open = await OpenAsync();
        SaveThree(open);
        open.Fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("/threads/2/", StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;
        await PublishAsync(open);
        var log = open.Test.ReadLog();
        foreach (var secret in new[] { "First", "Second", "Third", "Noor", "Refused by the test" })
        {
            await Assert.That(log).DoesNotContain(secret);
        }

        await Assert.That(log).Contains("publish-drafts");
    }
}
