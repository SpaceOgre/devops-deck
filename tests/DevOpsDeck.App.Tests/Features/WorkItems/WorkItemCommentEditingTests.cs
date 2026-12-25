using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>Editing an own comment of the fixtures' work item 4101; the dialog itself is in <c>PullRequestEditingTests</c>.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class WorkItemCommentEditingTests
{
    private const string Comment = "/workItems/4101/comments/205?";

    [Test]
    public async Task An_own_Markdown_comment_is_read_twice_and_changed_as_Markdown_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var (detail, actions) = (panel.Detail, test.Services.Actions);
        var row = detail.Comments.Single(c => c.Id == 205);
        await Assert.That(row.Edit!.CanExecute(row)).IsTrue();
        await Assert.That(detail.Comments.Where(c => c.Id != 205).All(c => c.Edit is null)).IsTrue();

        await Assert.That(detail.StartAction("edit-comment:204")).IsFalse();
        await Assert.That(detail.StartAction("edit-comment:205")).IsTrue();
        await Wait.ForAsync(actions.WhenConfirmingAsync());
        await Assert.That(actions.PendingTitle).IsEqualTo("Edit your comment on User Story 4101?");
        await Assert.That(actions.SentComment).IsEqualTo(row.Snapshot!.RawText);

        var running = actions.LastRun;
        actions.Comment += "\n\nDone.";
        actions.Confirm();
        await Assert.That(await Wait.ForAsync(running)).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(fixtures.Requests.Count(r => r.StartsWith("GET ", StringComparison.Ordinal) && r.Contains(Comment, StringComparison.Ordinal))).IsEqualTo(2);
        var sent = fixtures.Requests.Single(r => r.StartsWith("PATCH ", StringComparison.Ordinal));
        await Assert.That(sent).Contains(Comment + "format=markdown&api-version=7.2-preview.4");

        // The comment's own read is the last thing before it: the project is checked before that.
        var requests = fixtures.Requests.ToList();
        var patch = requests.IndexOf(sent);
        await Assert.That(requests[patch - 1]).StartsWith("GET ").And.Contains(Comment);
        await Assert.That(requests[patch - 2]).Contains("/workitemsbatch");
        await Assert.That(actions.LastResult!.Message).IsEqualTo("Saved your comment on User Story 4101.");
    }

    [Test]
    [Arguments("\"format\": \"html\"")]
    [Arguments("\"format\": \"other\"")]
    public async Task A_comment_that_is_not_marked_as_Markdown_says_why_it_is_not_edited_here(string format)
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/workItems/4101/comments", StringComparison.Ordinal)
            ? body.Replace("\"format\": \"markdown\"", format, StringComparison.Ordinal) : body;
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var row = panel.Detail.Comments.Single(c => c.Id == 205);

        await Assert.That(row.IsEditOff).IsTrue();
        await Assert.That(row.EditToolTip).IsEqualTo("This comment is kept as HTML, so it can only be edited in the browser.");

        // Pressed all the same (it takes the focus): it says why, and reads nothing.
        row.Edit!.Execute(row);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(row.EditToolTip);
        await Assert.That(fixtures.Requests.Any(r => r.Contains(Comment, StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task One_that_became_HTML_before_the_send_is_not_sent_as_Markdown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var actions = test.Services.Actions;
        await Assert.That(panel.Detail.StartAction("edit-comment:205")).IsTrue();
        await Wait.ForAsync(actions.WhenConfirmingAsync());
        actions.Comment = "Mine";
        fixtures.Capture.MapBody = (uri, body) => uri.Contains(Comment, StringComparison.Ordinal)
            ? body.Replace("\"format\": \"markdown\"", "\"format\": \"html\"", StringComparison.Ordinal) : body;

        await actions.ConfirmAndComeBackAsync();

        await Assert.That(fixtures.Requests.Any(r => r.StartsWith("PATCH ", StringComparison.Ordinal))).IsFalse();
        await Assert.That(actions.Editing.Notice!.Detail).StartsWith(WorkItemCommentText.NotMarkdown);
        await Assert.That(actions.Comment).IsEqualTo("Mine");
        actions.Cancel();
        await actions.LastRun;
    }

    private static async Task<WorkItemPanel> OpenAsync(DefaultFixtures fixtures, TestServices test)
    {
        var panel = new WorkItemPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        panel.Detail.Selection.SelectRow(panel.VisibleRows().Single(r => r.Id == 4101));
        await Wait.UntilAsync(() => panel.Detail.Comments.Count > 0);
        return panel;
    }
}
