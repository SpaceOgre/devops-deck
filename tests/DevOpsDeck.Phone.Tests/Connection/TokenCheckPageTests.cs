using System.Net;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Connection;

public sealed class TokenCheckPageTests
{
    [Test]
    public async Task The_stored_token_is_checked_at_a_tap_and_the_result_is_kept_without_it()
    {
        using var phone = await ConnectedAsync();
        var page = phone.App.Checking;
        await Assert.That(page.Row).IsEqualTo("Not checked yet");
        var before = phone.Invented.Requests.Count;

        await phone.App.CheckTokenAsync();

        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new TokenCheckScreen());
        await Assert.That(phone.Invented.Requests.Count - before).IsEqualTo(11);
        await Assert.That(phone.Invented.Unanswered).IsEmpty();
        await Assert.That(page.Title).IsEqualTo("This token works");
        await Assert.That(page.Under!).StartsWith("It belongs to Alex Example. Checked ").And.DoesNotContain("now");
        await Assert.That(page.Reads.Select(r => r.Name).Take(2)).IsEquivalentTo(["Pull requests and code", "Work items and sprints"]);
        await Assert.That(page.Reads.Single(r => r.Name == "Failed tests of a run"))
            .IsEqualTo(new CheckLine("Failed tests of a run", PartState.Without, "Not in this token: they are not shown. Test Management: Read adds them."));
        await Assert.That(page.CanExtend).IsTrue();
        await Assert.That(page.Writes.Select(w => w.State).Distinct()).IsEquivalentTo([WriteState.NotTried]);
        await Assert.That(page.Row).StartsWith("Checked ").And.EndsWith(", all it needs works");
        await Assert.That(File.ReadAllText(Path.Combine(phone.Folder, "settings.json"))).DoesNotContain(InventedAzureDevOps.Token);
    }

    [Test]
    public async Task A_restart_shows_the_kept_result_and_checks_nothing()
    {
        using var phone = await ConnectedAsync();
        await phone.App.CheckTokenAsync();
        var app = phone.Again();
        var before = phone.Invented.Requests.Count;

        await app.StartAsync();
        app.Navigation.Push(new TokenCheckScreen());

        await Assert.That(phone.Invented.Requests.Count).IsEqualTo(before);
        await Assert.That(app.Checking.Under!).StartsWith("It belongs to Alex Example. Checked ");
        await Assert.That(app.Checking.Reads).IsNotEmpty();
    }

    [Test]
    public async Task A_refused_token_is_said_and_what_is_on_the_phone_stays()
    {
        using var phone = await ConnectedAsync();
        await phone.App.CheckTokenAsync();
        phone.Invented.Pretends = Pretend.TokenExpired;

        await phone.App.Checking.CheckAsync();

        var page = phone.App.Checking;
        await Assert.That(page.IsRefused).IsTrue();
        await Assert.That(page.Banner!.Lead).IsEqualTo("Azure DevOps does not accept this token");
        await Assert.That(page.Title).IsNull();
        await Assert.That(page.Reads).IsEmpty();
        await Assert.That(page.Writes).IsEmpty();
        await Assert.That(page.Row).StartsWith("Not accepted. Checked ");
        await Assert.That(phone.HasToken).IsTrue();
        await Assert.That(phone.App.Settings.Connection).IsNotNull();
    }

    [Test]
    [Arguments(Pretend.NoNetwork, "No network")]
    [Arguments(Pretend.AskedToWait, "The token was not checked")]
    public async Task What_is_not_known_never_replaces_what_is(Pretend pretend, string lead)
    {
        using var phone = await ConnectedAsync();
        await phone.App.CheckTokenAsync();
        var kept = phone.App.Settings.Shown!.AboutToken!.Check;
        var reads = phone.App.Checking.Reads;
        phone.Invented.Pretends = pretend;

        await phone.App.Checking.CheckAsync();

        var page = phone.App.Checking;
        await Assert.That(page.Banner!.Lead).IsEqualTo(lead);
        await Assert.That(page.IsRefused).IsFalse();
        await Assert.That(page.Title).IsEqualTo("The last check");
        await Assert.That(page.Reads).IsEquivalentTo(reads);
        await Assert.That(page.Writes).IsEmpty();
        await Assert.That(page.CanExtend).IsFalse();
        await Assert.That(phone.App.Settings.Shown!.AboutToken!.Check).IsSameReferenceAs(kept);
    }

    [Test]
    public async Task Trouble_at_Azure_DevOps_for_one_part_keeps_what_was_known_of_it()
    {
        var isBroken = false;
        using var phone = await ConnectedAsync(inner => new FailingNetwork(inner)
        {
            Answer = r => isBroken && r.RequestUri!.AbsolutePath.EndsWith("/_apis/wiki/wikis", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError) { RequestMessage = r } : null,
        });
        await phone.App.CheckTokenAsync();
        isBroken = true;

        await phone.App.Checking.CheckAsync();

        var wiki = phone.App.Checking.Reads.Single(r => r.Name == "Wiki");
        await Assert.That(wiki.State).IsEqualTo(PartState.Works);
        await Assert.That(wiki.Detail!).StartsWith("Not known now. This is from ");
        await Assert.That(phone.App.Checking.Title).IsEqualTo("Not all of it is known");
        await Assert.That(phone.App.Checking.Row).EndsWith(", not all of it is known");
    }

    [Test]
    public async Task A_missing_scope_is_named_and_works_again_after_a_check()
    {
        using var phone = await ConnectedAsync();
        phone.Invented.Pretends = Pretend.NoPipelineScope;
        await phone.App.Session!.RefreshAsync(Place.MyWork, pulled: true);
        await phone.App.Session.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(phone.App.Session.MyRuns.Missing).IsNotNull();
        await phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Reads.Single(r => r.Name == "Pipelines and approvals").State).IsEqualTo(PartState.Without);

        // The scope was ticked on the same token.
        phone.Invented.Pretends = Pretend.Nothing;
        var session = phone.App.Session;
        await phone.App.Checking.CheckAsync();
        await Assert.That(phone.App.Session).IsNotSameReferenceAs(session);
        var before = phone.Invented.Requests.Count(r => r.Contains("/_apis/pipelines/approvals", StringComparison.Ordinal));
        await phone.App.Session!.RefreshAsync(Place.MyWork, pulled: false);

        await Assert.That(phone.Invented.Requests.Count(r => r.Contains("/_apis/pipelines/approvals", StringComparison.Ordinal))).IsGreaterThan(before);
        await Assert.That(phone.App.Session.MyRuns.Missing).IsNull();
    }

    [Test]
    public async Task A_needed_part_that_is_not_in_the_token_is_a_fault()
    {
        using var phone = await ConnectedAsync();
        phone.Invented.Pretends = Pretend.NoCodeScope;

        await phone.App.CheckTokenAsync();

        await Assert.That(phone.App.Checking.Title).IsEqualTo("Something is missing");
        await Assert.That(phone.App.Checking.Row).EndsWith(", something is missing");
        await Assert.That(phone.App.Checking.CanExtend).IsTrue();
    }

    [Test]
    public async Task A_check_ends_when_another_screen_comes_on_top_of_it()
    {
        using var phone = await ConnectedAsync();
        phone.Invented.Pretends = Pretend.Slow;
        var session = phone.App.Session;

        var check = phone.App.CheckTokenAsync();
        phone.App.Navigation.Push(new WorkItemScreen(4101));
        await check;

        await Assert.That(phone.App.Checking.IsChecking).IsFalse();
        await Assert.That(phone.App.Settings.Shown!.AboutToken).IsNull();
        await Assert.That(phone.App.Session).IsSameReferenceAs(session);
    }

    [Test]
    public async Task The_session_is_opened_anew_when_an_open_question_is_closed()
    {
        using var phone = await ConnectedAsync();
        var session = phone.App.Session!;
        var item = session.WorkItem(4101);
        await item.OpenAsync();
        await session.States.TapAsync(session.States.ChoicesOf(item).First(c => c.Move?.AsksFirst == true).Move!);
        await Assert.That(session.States.Asking).IsNotNull();
        var found = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        phone.App.Changed += () =>
        {
            if (phone.App.Settings.Shown?.AboutToken?.Check is not null && !phone.App.Checking.IsChecking)
            {
                found.TrySetResult();
            }
        };

        var check = phone.App.Checking.CheckAsync();
        await found.Task.WaitAsync(TimeSpan.FromMinutes(1));

        await Assert.That(check.IsCompleted).IsFalse();
        await Assert.That(phone.App.Session).IsSameReferenceAs(session);
        phone.App.Back();
        await check.WaitAsync(TimeSpan.FromMinutes(1));

        await Assert.That(phone.App.Session).IsNotSameReferenceAs(session);
    }

    [Test]
    public async Task An_answer_that_does_not_show_the_approval_is_not_noted_as_working()
    {
        using var phone = await ConnectedAsync(inner => new FailingNetwork(inner)
        {
            Answer = r => r.Method == HttpMethod.Patch
                ? new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = r, Content = new StringContent("""{"count":0,"value":[]}""", System.Text.Encoding.UTF8, "application/json") }
                : null,
        });
        var id = Guid.NewGuid();

        var answered = await phone.App.Session!.Send.AnswerApprovalAsync(
            new AnswerPermission(id, ApprovalStatus.Approved, phone.App.Environment.Time), id, ApprovalStatus.Approved, null, Guid.NewGuid());

        var sent = answered switch
        {
            ApprovalSent s => s.Result.Outcome,
            SendIsBusy => throw new InvalidOperationException("Busy."),
        };
        await Assert.That(sent).IsEqualTo(SendOutcome.MayHaveBeenSent);
        await Assert.That(phone.App.Settings.Shown!.AboutToken).IsNull();
    }

    [Test]
    public async Task A_refusal_of_what_is_read_before_a_write_is_not_noted()
    {
        var isRefusing = false;
        using var phone = await ConnectedAsync(inner => new FailingNetwork(inner)
        {
            Answer = r => isRefusing && r.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/workitemsbatch", StringComparison.OrdinalIgnoreCase)
                ? new HttpResponseMessage(HttpStatusCode.Forbidden) { RequestMessage = r } : null,
        });
        isRefusing = true;

        var answer = await phone.App.Session!.Send.ChangeStateAsync(4101, 1, "Active");

        await Assert.That(answer!.Result.Outcome).IsEqualTo(SendOutcome.Refused);
        await Assert.That(phone.Invented.Requests.Where(r => r.StartsWith("PATCH", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(phone.App.Settings.Shown!.AboutToken).IsNull();
    }

    [Test]
    public async Task One_check_runs_at_a_time_and_ends_when_its_screen_is_left()
    {
        using var phone = await ConnectedAsync();
        phone.Invented.Pretends = Pretend.Slow;
        var session = phone.App.Session;

        var check = phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.IsChecking).IsTrue();
        await phone.App.Checking.CheckAsync();
        await Assert.That(check.IsCompleted).IsFalse();
        phone.App.Back();
        await check;

        await Assert.That(phone.App.Checking.IsChecking).IsFalse();
        await Assert.That(phone.App.Settings.Shown!.AboutToken).IsNull();
        await Assert.That(phone.App.Checking.Banner).IsNull();
        await Assert.That(phone.App.Session).IsSameReferenceAs(session);
    }

    [Test]
    public async Task A_write_says_when_it_last_worked_or_was_refused()
    {
        using var phone = await ConnectedAsync();
        await phone.App.Session!.Send.CommentOnWorkItemAsync(4101, "An invented comment");
        phone.Invented.Pretends = Pretend.OnlyReads;
        await phone.App.Session.Send.ChangeStateAsync(4101, 1, "Active");
        phone.Invented.Pretends = Pretend.Nothing;

        await phone.App.CheckTokenAsync();

        var writes = phone.App.Checking.Writes;
        await Assert.That(writes.Single(w => w.Name == "Comment on work items").State).IsEqualTo(WriteState.Worked);
        await Assert.That(writes.Single(w => w.Name == "Comment on work items").Under).StartsWith("Worked ");
        await Assert.That(writes.Single(w => w.Name == "Change the state of a work item").State).IsEqualTo(WriteState.Refused);
        await Assert.That(writes.Single(w => w.Name == "Change the state of a work item").Under).StartsWith("Refused ").And.EndsWith(", for one item");
        await Assert.That(writes.Single(w => w.Name == "Comment on pull requests").Under).IsEqualTo("Not tried with this token");
        await Assert.That(File.ReadAllText(Path.Combine(phone.Folder, "settings.json"))).DoesNotContain("invented comment");
    }

    [Test]
    public async Task A_write_that_does_not_arrive_says_nothing()
    {
        using var phone = await ConnectedAsync();
        phone.Invented.Pretends = Pretend.NoNetwork;

        await phone.App.Session!.Send.CommentOnWorkItemAsync(4101, "An invented comment");

        await Assert.That(phone.App.Settings.Shown!.AboutToken).IsNull();
    }

    [Test]
    public async Task It_goes_with_the_token_and_the_project()
    {
        using var phone = await ConnectedAsync();
        await phone.App.Session!.Send.CommentOnWorkItemAsync(4101, "An invented comment");
        await phone.App.CheckTokenAsync();
        var connection = phone.App.Settings.Connection!;

        // The same token again: nothing changes.
        await phone.App.SaveAsync(connection, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Settings.Shown!.AboutToken!.Check).IsNotNull();

        // Another project: nothing is known of it there, and what is known of this one stays.
        await phone.App.SaveAsync(connection with { Project = "Another", ProjectId = Guid.NewGuid() }, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Settings.Shown!.AboutToken).IsNull();
        await Assert.That(phone.App.Settings.Find(connection.ProjectId)!.AboutToken!.Check).IsNotNull();

        // Another team: what it reads there is not known, what it may write stays.
        await phone.App.SaveAsync(connection with { Team = "Another", TeamId = Guid.NewGuid() }, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Settings.Shown!.AboutToken!.Check).IsNull();
        await Assert.That(phone.App.Settings.Shown.AboutToken.Writes).Count().IsEqualTo(1);

        // A new token.
        await phone.App.SaveAsync(connection, "another-invented-token");
        await Assert.That(phone.App.Settings.Shown!.AboutToken).IsNull();
    }

    [Test]
    public async Task Disconnect_forgets_it()
    {
        using var phone = await ConnectedAsync();
        await phone.App.CheckTokenAsync();

        phone.App.Disconnect();

        await Assert.That(phone.App.Settings.Projects).IsEmpty();
        await Assert.That(File.ReadAllText(Path.Combine(phone.Folder, "settings.json"))).DoesNotContain("Alex Example");
    }

    /// <summary>A new write needs a name on the screen.</summary>
    [Test]
    public async Task Every_write_has_a_name() =>
        await Assert.That(TokenCheckPage.WriteLines).IsEquivalentTo(PhoneWrites.All.Select(w => w.Request.For));

    private static async Task<InventedApp> ConnectedAsync(Func<HttpMessageHandler, HttpMessageHandler>? network = null)
    {
        var phone = new InventedApp(startsConnected: true, network: network);
        await phone.App.StartAsync();
        return phone;
    }
}
