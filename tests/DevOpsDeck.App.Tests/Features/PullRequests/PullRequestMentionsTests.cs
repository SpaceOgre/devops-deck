using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Mention suggestions on the fixtures' !4821: who is offered, what is read and when, and what a reply, a new comment and
/// a line comment send. The view's part (keys, placement) is in the UI tests.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PullRequestMentionsTests
{
    private const string Robin = "@<5A3C1E00-0000-4000-8000-000000000002>";

    private static async Task<PullRequestPanel> OpenAsync(DefaultFixtures fixtures, TestServices test)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        return panel;
    }

    private static async Task<ActionPipeline> DialogAsync(PullRequestDetailViewModel detail, TestServices test, string kind)
    {
        switch (kind)
        {
            case "reply":
                detail.ShowTab(PullRequestTab.Comments);
                detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 2));
                await Assert.That(detail.StartAction(PullRequestActions.Reply.Name)).IsTrue();
                break;
            case "new":
                await Assert.That(detail.StartAction(PullRequestActions.NewComment.Name)).IsTrue();
                break;
            default:
                await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
                await detail.AllLoaded;
                await Assert.That(detail.StartAction("line:28")).IsTrue();
                await Assert.That(detail.StartAction(PullRequestActions.CommentOnLine.Name)).IsTrue();
                break;
        }

        await test.Services.Actions.WhenConfirmingAsync();
        return test.Services.Actions;
    }

    // Types the text with the caret at its end, as the dialog's box does, and waits for both groups.
    private static async Task<MentionSuggestions> TypeAsync(ActionPipeline pipeline, string text)
    {
        var mentions = pipeline.Mentions!;
        pipeline.Comment = text;
        mentions.Suggestions.Update(text.Length, typed: true);
        await mentions.Suggestions.WhenLoadedAsync();
        return mentions.Suggestions;
    }

    // What choosing the selected row does in the view.
    private static void Choose(ActionPipeline pipeline)
    {
        var mentions = pipeline.Mentions!;
        var choice = mentions.Suggestions.Accept()!;
        var shown = choice.Shown;
        pipeline.Comment = pipeline.Comment[..choice.At] + shown + " ";
        mentions.Draft.Mark(choice.At, choice.Person!.Id, choice.Person.Name);
    }

    private static int TeamReads(DefaultFixtures fixtures) =>
        fixtures.Requests.Count(r => r.Contains("/members?", StringComparison.Ordinal));

    [Test]
    [Arguments("reply")]
    [Arguments("new")]
    [Arguments("line")]
    public async Task Every_pull_request_comment_sends_the_chosen_person_by_id(string kind)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var pipeline = await DialogAsync(panel.Detail, test, kind);

        await TypeAsync(pipeline, "Look @robin");
        Choose(pipeline);

        // The dialog's "what is sent" has the id at once, as the request's JSON writes it.
        await Assert.That(pipeline.Comment).IsEqualTo("Look @Robin Sample ");
        await Assert.That(pipeline.SentComment).IsEqualTo($"Look {Robin} ");
        await Assert.That(pipeline.PendingDetails).Contains("@\\u003C5A3C1E00-0000-4000-8000-000000000002\\u003E");
        await Assert.That(pipeline.PendingDetails).DoesNotContain("@Robin Sample");

        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        var body = fixtures.Bodies.Single().Body;
        await Assert.That(body).Contains("Look @\\u003C5A3C1E00-0000-4000-8000-000000000002\\u003E ");
    }

    [Test]
    public async Task The_preview_names_the_chosen_person()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var pipeline = await DialogAsync(panel.Detail, test, "reply");
        await TypeAsync(pipeline, "@robin");
        Choose(pipeline);

        pipeline.TogglePreview();

        await Assert.That(pipeline.PreviewMarkdown).IsEqualTo($"{Robin} ");
        await Assert.That(pipeline.PreviewMentions!.FindPerson(Guid.Parse("5a3c1e00-0000-4000-8000-000000000002"))!.Person.Name).IsEqualTo("Robin Sample");
        pipeline.Cancel();
    }

    [Test]
    public async Task The_pull_requests_people_come_first_then_the_team_and_the_user_last()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var pipeline = await DialogAsync(panel.Detail, test, "new");

        var list = await TypeAsync(pipeline, "@");
        var rows = list.Rows.Cast<MentionPersonRow>().Select(r => (r.Person.Name, r.Person.Label)).ToList();

        await Assert.That(rows[0]).IsEqualTo(("Ivo Sample", "Reviewer"));
        await Assert.That(rows).Contains(("[Sample Project]\\Sample Project Team", "Reviewer · group"));
        await Assert.That(rows).Contains(("Robin Sample", "In your team"));
        await Assert.That(rows[^1]).IsEqualTo(("Alex Example", "Author"));
        await Assert.That(rows.Select(r => r.Name).Distinct().Count()).IsEqualTo(rows.Count);
        // Groups and service accounts of the team are not offered.
        await Assert.That(rows.Select(r => r.Name)).DoesNotContain("[Sample Project]\\Testers");
        await Assert.That(rows.Select(r => r.Name)).DoesNotContain(n => n.Contains("Build Service", StringComparison.Ordinal));
        pipeline.Cancel();
    }

    [Test]
    public async Task The_team_is_read_at_the_first_at_and_only_once_for_the_connection()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var first = await DialogAsync(panel.Detail, test, "new");
        await TypeAsync(first, "no mention, an e-mail a@b.se and `@code`");
        await Assert.That(TeamReads(fixtures)).IsEqualTo(0);

        await TypeAsync(first, "@");
        await TypeAsync(first, "@ro");
        await Assert.That(TeamReads(fixtures)).IsEqualTo(1);
        first.Cancel();
        await first.LastRun;

        var second = await DialogAsync(panel.Detail, test, "reply");
        var list = await TypeAsync(second, "@ro");

        await Assert.That(TeamReads(fixtures)).IsEqualTo(1);
        await Assert.That(list.Rows.Cast<MentionPersonRow>().Select(r => r.Person.Name)).Contains("Robin Sample");
        second.Cancel();
    }

    [Test]
    public async Task Another_connection_reads_its_own_team()
    {
        using var fixtures = new DefaultFixtures();
        using var other = new DefaultFixtures();
        var log = new MemoryLog();

        await fixtures.Connection.TeamMembers.ReadAsync(log);
        await other.Connection.TeamMembers.ReadAsync(log);
        await fixtures.Connection.TeamMembers.ReadAsync(log);

        await Assert.That(TeamReads(fixtures)).IsEqualTo(1);
        await Assert.That(TeamReads(other)).IsEqualTo(1);
    }

    [Test]
    public async Task A_team_that_cannot_be_read_leaves_the_pull_requests_people_and_says_so_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => uri.Contains("/members?", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var panel = await OpenAsync(fixtures, test);
        var pipeline = await DialogAsync(panel.Detail, test, "new");

        var list = await TypeAsync(pipeline, "secret text @no");

        await Assert.That(list.Rows.Cast<MentionPersonRow>().Select(r => r.Person.Name)).Contains("Noor Sample");
        await Assert.That(list.Note).IsEqualTo(MentionSources.TeamNote);
        var line = test.ReadLog().Split('\n').Single(l => l.Contains(" mentions: ", StringComparison.Ordinal));
        await Assert.That(line).Contains("Team members for mention suggestions");
        // The path names the project and team, as every failed request's line does; no person and nothing typed.
        foreach (var secret in new[] { "secret text", "Noor", "Sample User", "000000000002" })
        {
            await Assert.That(line).DoesNotContain(secret);
        }

        pipeline.Cancel();
    }

    [Test]
    [Arguments(500, 2)]
    [Arguments(503, 2)]
    [Arguments(401, 1)]
    [Arguments(403, 1)]
    public async Task A_temporary_failure_of_the_team_read_is_tried_again_by_the_next_read(int status, int reads)
    {
        using var fixtures = new DefaultFixtures();
        var asked = 0;
        fixtures.Capture.Status = (_, uri) =>
        {
            if (!uri.Contains("/members?", StringComparison.Ordinal))
            {
                return null;
            }

            asked++;
            return (System.Net.HttpStatusCode)status;
        };
        var log = new MemoryLog();

        await fixtures.Connection.TeamMembers.ReadAsync(log);
        var afterOne = asked;
        asked = 0;
        await fixtures.Connection.TeamMembers.ReadAsync(log);

        // The client's own retries are inside one read.
        await Assert.That(afterOne).IsGreaterThan(0);
        await Assert.That(asked > 0).IsEqualTo(reads == 2);
    }

    /// <summary>Told to wait, and not how long: a minute.</summary>
    [Test]
    public async Task It_is_not_tried_again_before_the_time_to_wait_is_over()
    {
        using var fixtures = new DefaultFixtures();
        var asked = 0;
        fixtures.Capture.Status = (_, uri) =>
        {
            asked += uri.Contains("/members?", StringComparison.Ordinal) ? 1 : 0;
            return uri.Contains("/members?", StringComparison.Ordinal) ? System.Net.HttpStatusCode.TooManyRequests : null;
        };
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var members = new DevOpsDeck.App.Shared.People.TeamMembers(fixtures.Connection.Core, "project", "team", time);

        await members.ReadAsync(new MemoryLog());
        var first = asked;
        time.Advance(TimeSpan.FromSeconds(59));
        await Assert.That((await members.ReadAsync(new MemoryLog())).Failed).IsTrue();
        await Assert.That(asked).IsEqualTo(first);
        time.Advance(TimeSpan.FromSeconds(1));
        await members.ReadAsync(new MemoryLog());
        await Assert.That(asked).IsGreaterThan(first);
    }

    [Test]
    public async Task No_answer_is_tried_again_too()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/members?", StringComparison.Ordinal);
        var log = new MemoryLog();
        var first = await fixtures.Connection.TeamMembers.ReadAsync(log);
        fixtures.Capture.NoAnswer = null;

        var second = await fixtures.Connection.TeamMembers.ReadAsync(log);

        await Assert.That(first.Failed).IsTrue();
        await Assert.That(second.Failed).IsFalse();
        await Assert.That(second.Members).IsNotEmpty();
    }

    [Test]
    public async Task Another_kind_of_exception_is_a_failed_read_and_is_tried_again()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Hold = uri => uri.Contains("/members?", StringComparison.Ordinal)
            ? Task.FromException(new InvalidOperationException("secret detail"))
            : Task.CompletedTask;
        var log = new MemoryLog();

        var first = await fixtures.Connection.TeamMembers.ReadAsync(log);
        fixtures.Capture.Hold = null;
        var second = await fixtures.Connection.TeamMembers.ReadAsync(log);

        await Assert.That(first.Failed).IsTrue();
        await Assert.That(second.Failed).IsFalse();
        await Assert.That(log.ToString()).DoesNotContain("secret detail");
    }

    [Test]
    [Arguments("", "team")]
    [Arguments("project", " ")]
    public async Task Nothing_is_asked_without_a_project_and_a_team(string project, string team)
    {
        using var fixtures = new DefaultFixtures();
        var members = new DevOpsDeck.App.Shared.People.TeamMembers(fixtures.Connection.Core, project, team, TimeProvider.System);

        var read = await members.ReadAsync(new MemoryLog());

        await Assert.That(read.Failed).IsTrue();
        await Assert.That(TeamReads(fixtures)).IsEqualTo(0);
    }

    [Test]
    public async Task The_team_read_teaches_the_sign_in_names_the_list_tells_people_apart_by()
    {
        using var fixtures = new DefaultFixtures();

        var read = await fixtures.Connection.TeamMembers.ReadAsync(new MemoryLog());

        await Assert.That(read.Members.Select(m => fixtures.Connection.SignInNames.Find(m.Id)))
            .IsEquivalentTo(read.Members.Select(m => m.UniqueName));
    }

    [Test]
    public async Task People_without_an_id_service_accounts_and_thread_groups_are_left_out()
    {
        await Assert.That(MentionSources.IsService("Sample Project Build Service", null)).IsTrue();
        await Assert.That(MentionSources.IsService("Account", "svc.abc")).IsTrue();
        await Assert.That(MentionSources.IsService("Account", "s2s.abc")).IsTrue();
        await Assert.That(MentionSources.IsService("Account", null, @"Build\abc")).IsTrue();
        await Assert.That(MentionSources.IsService("Robin Sample", "aad.abc", "robin@example.com")).IsFalse();
        await Assert.That(PullRequestMentionSources.People(null, null)).IsEmpty();
    }
}
