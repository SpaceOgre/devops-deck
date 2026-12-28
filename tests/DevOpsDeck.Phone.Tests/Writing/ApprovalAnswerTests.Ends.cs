using System.Text.Json.Nodes;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>How an answer ends, and what is kept of it.</summary>
public sealed partial class ApprovalAnswerTests
{
    /// <summary>Azure DevOps says yes, and not that it has my answer: that may be so, and only a read tells.</summary>
    [Test]
    [Arguments("nothing")]
    [Arguments("another approval")]
    [Arguments("still waits")]
    [Arguments("the other answer")]
    [Arguments("another's answer")]
    [Arguments("no steps, pending")]
    [Arguments("a hole in the steps")]
    [Arguments("only a hole")]
    [Arguments("not to be read")]
    public async Task A_yes_without_my_answer_in_it_is_not_called_one(string body)
    {
        var wire = new Wire { Answer = _ => body == "not to be read" ? Json("{\"count\":") : body == "nothing" ? Json("""{"count":0,"value":[]}""") : Updated(Orders, a => With(a, body)) };
        using var phone = await OpenAsync(wire, Orders);
        Answers(phone).Write(Ask(phone, Orders), "Ship it");
        await ConfirmAsync(phone);
        var page = Page(phone, Orders);
        await Assert.That(phone.App.TakeWords()).StartsWith("Your answer to Deploy to Test").And.Contains("may have been sent");

        // Read since, and it still waits: offered again, with its comment, and never sent again by itself.
        await Assert.That((page.Shown!.MyAnswer, page.HasButtons, Answers(phone).Check(page).CanRun)).IsEqualTo((null, true, true));
        await Assert.That(Answers(phone).WordsOf(page.Id)).Contains("may yet arrive");
        await Assert.That(Ask(phone, Orders).Comment).IsEqualTo("Ship it");
        await Assert.That(wire.Written).HasSingleItem();

        static void With(JsonNode a, string body)
        {
            var mine = a["steps"]![0]!;
            switch (body)
            {
                case "another approval":
                    (a["id"], mine["status"], mine["actualApprover"]) = (Id(Web).ToString(), "approved", mine["assignedApprover"]!.DeepClone());
                    break;
                case "the other answer":
                    (mine["status"], mine["actualApprover"]) = ("rejected", mine["assignedApprover"]!.DeepClone());
                    break;
                case "another's answer":
                    var other = a["steps"]![1]!;
                    (other["status"], other["actualApprover"]) = ("approved", new JsonObject { ["id"] = "5a3c1e00-0000-4000-8000-0000000000ff", ["displayName"] = "Sam Sample" });
                    break;
                case "a hole in the steps":
                    Mine(a, "approved");
                    a["steps"]!.AsArray().Add(null);
                    break;
                case "only a hole":
                    a["steps"] = new JsonArray((JsonNode?)null);
                    break;
                case "no steps, pending":
                    a.AsObject().Remove("steps");
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>A yes that says nothing, while the approval cannot be read either: the buttons stay off.</summary>
    [Test]
    public async Task A_yes_without_my_answer_keeps_the_buttons_off_until_it_is_read()
    {
        var wire = new Wire();
        wire.Answer = _ =>
        {
            Change(wire, "the approval cannot be read");
            return Json("""{"count":0,"value":[]}""");
        };
        using var phone = await OpenAsync(wire, Orders);
        _ = Ask(phone, Orders);
        await ConfirmAsync(phone);
        await Assert.That((Answers(phone).IsUnsure(Id(Orders)), Answers(phone).Check(Page(phone, Orders)).CanRun)).IsEqualTo((true, false));
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>A rejection says too that a later run is there, and what it is about, also when no target is known.</summary>
    [Test]
    [Arguments(true, "web main @ 4e5f6a7, web Deploy release-20261214.2")]
    [Arguments(false, "web Deploy release-20261214.2")]
    public async Task A_rejection_says_what_it_is_about_and_that_a_later_run_is_there(bool hasProfile, string subject)
    {
        using var phone = await OpenAsync(new Wire(), Web, hasProfile ? _profile : null);
        var question = Ask(phone, Web, approves: false);
        await Assert.That(question.Subject).IsEqualTo(subject);
        await Assert.That(question.Warnings.Select(w => (w.Title, w.Run))).IsEquivalentTo([("There is a later run.", (int?)9132)]);
    }

    /// <summary>That a run came after it stands before all else there is to know.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task The_later_run_is_said_first(bool hasProfile)
    {
        using var phone = await OpenAsync(new Wire(), Web, hasProfile ? _profile : null);
        var other = hasProfile ? "It may be an older version." : "What it replaces is not known.";
        await Assert.That(string.Join('|', Page(phone, Web).Warnings.Select(w => w.Title))).IsEqualTo($"There is a later run.|{other}");
        await Assert.That(string.Join('|', Ask(phone, Web).Warnings.Select(w => w.Title))).IsEqualTo($"There is a later run.|{other}");
    }

    /// <summary>What was written against it never goes with a yes: each answer has its own text, also after a restart.</summary>
    [Test]
    public async Task A_text_is_of_one_answer()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        Answers(phone).Write(Ask(phone, Orders, approves: false), "Broken, do not deploy");
        phone.App.Back();
        await Assert.That(Ask(phone, Orders).Comment).IsEmpty();
        phone.App.Left();
        phone.Again();
        await phone.App.StartAsync();
        await OpenPageAsync(phone, Orders);
        await Assert.That(Ask(phone, Orders).Comment).IsEmpty();
        phone.App.Back();
        await Assert.That(Ask(phone, Orders, approves: false).Comment).IsEqualTo("Broken, do not deploy");
        phone.App.Back();
        _ = Ask(phone, Orders);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Orders, "approved")]);

        // It is answered: the other text has nothing to go with any more.
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "comments"))).IsFalse();
    }

    /// <summary>It says that this is about approvals, names the one permission, and offers the browser until it is read again.</summary>
    [Test]
    [Arguments(403)]
    [Arguments(401)]
    public async Task A_refusal_names_what_answers_an_approval(int status)
    {
        using var phone = await OpenAsync(new Wire { Answer = _ => Wire.Answered(status) }, Orders);
        await Assert.That(Answers(phone).IsRefused(Id(Orders))).IsFalse();
        _ = Ask(phone, Orders);
        await ConfirmAsync(phone);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new ApprovalRefusedSheet(Id(Orders)));
        await Assert.That(WriteScopes.ApprovalRefused).Contains("may lack Pipeline Resources: Use, or you may not");
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain("efused");
        await Assert.That(Answers(phone).WordsOf(Id(Orders))).Contains(WriteScopes.ApprovalRefused).And.Contains("Pipeline Resources: Use").And.Contains("in the browser").And.DoesNotContain("Work Items");
        await Assert.That(Page(phone, Orders).Address).IsNotNull();
        await Assert.That(Answers(phone).IsRefused(Id(Orders))).IsTrue();
        phone.App.Back();
        _ = Ask(phone, Orders);
        await Assert.That(Answers(phone).IsRefused(Id(Orders))).IsFalse();
    }

    /// <summary>Disconnecting waits for an answer that has gone out: else nobody would ever be told that it may have arrived.</summary>
    [Test]
    [Arguments(200, true, "Your approval was sent: a deployment may start.")]
    [Arguments(200, false, "Your rejection was sent.")]
    [Arguments(403, true, "Your approval was not sent.")]
    [Arguments(403, false, "Your rejection was not sent.")]
    [Arguments(500, true, PhoneApp.NotHeard)]
    public async Task Disconnecting_waits_for_an_answer_on_its_way(int status, bool approves, string said)
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task, Answer = status == 200 ? null : _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire, Orders);
        Answers(phone).Write(Ask(phone, Orders, approves), "Ship it");
        var sending = ConfirmAsync(phone);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        phone.App.Disconnect();
        phone.App.Disconnect();
        await Assert.That((phone.App.IsDisconnecting, phone.App.Session is not null)).IsEqualTo((true, true));
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsTrue();
        until.SetResult();
        await sending;
        await Assert.That((phone.App.IsDisconnecting, phone.App.Session, phone.App.Front)).IsEqualTo((false, null, PhoneFront.Connecting));
        await Assert.That(phone.App.Connecting!.Reason).IsEqualTo(said);
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes")) || File.Exists(Path.Combine(phone.Folder, "comments"))).IsFalse();
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>One that is still being read once more has not gone out: who disconnects then sends nothing.</summary>
    [Test]
    public async Task Disconnecting_before_it_goes_sends_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        var question = Ask(phone, Orders);
        await Answers(phone).ConfirmAsync(question, _ =>
        {
            wire.OnRead = (ById + Id(Orders), () =>
            {
                wire.OnRead = null;
                phone.App.Disconnect();
                return Task.FromResult(Json(File.ReadAllText(FileOf(Orders))));
            }
            );
            return Task.FromResult(true);
        });
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That((phone.App.IsDisconnecting, phone.App.Session, phone.App.Connecting!.Reason)).IsEqualTo((false, null, "Your approval was not sent."));
    }

    /// <summary>While it waits for the answer, no vote goes out any more.</summary>
    [Test]
    public async Task Disconnecting_gives_no_permit_for_a_vote_while_it_waits()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var phone = await OpenAsync(wire, Orders);
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        var send = phone.App.Session!.Send;
        _ = Ask(phone, Orders);
        var sending = ConfirmAsync(phone);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(send.MayChangePullRequests()).IsTrue();
        phone.App.Disconnect();
        await Assert.That((phone.App.IsDisconnecting, send.MayChangePullRequests())).IsEqualTo((true, false));
        until.SetResult();
        await sending;
    }

    /// <summary>An answer that stops in its middle ends never: the wait does, and says that nobody heard, also at the next starts until it is connected again.</summary>
    [Test]
    public async Task Disconnecting_does_not_wait_for_ever()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var phone = await OpenAsync(wire, Orders);
        await Assert.That(phone.App.WaitsAtMost).IsEqualTo(TimeSpan.FromSeconds(90));
        phone.App.WaitsAtMost = TimeSpan.FromMilliseconds(1);
        _ = Ask(phone, Orders);
        var sending = ConfirmAsync(phone);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await DisconnectedAsync(phone.App);
        await Assert.That((phone.App.IsDisconnecting, phone.App.Session, phone.HasToken, phone.App.Connecting!.Reason)).IsEqualTo((false, null, false, PhoneApp.NotHeard));

        // Its end comes late, and changes nothing.
        var connecting = phone.App.Connecting;
        until.SetResult();
        await sending;
        await Assert.That((phone.App.Connecting, phone.App.TakeWords())).IsEqualTo((connecting, null));
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
        await phone.Again().StartAsync();
        await Assert.That(phone.App.Connecting!.Reason).IsEqualTo(PhoneApp.NotHeard);
        await phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Settings.LeftUnheard).IsFalse();
    }

    /// <summary>One that never went out is not called unheard when the wait ends.</summary>
    [Test]
    public async Task The_wait_ends_too_when_nothing_went_out()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        phone.App.WaitsAtMost = TimeSpan.FromMilliseconds(1);
        var held = new TaskCompletionSource<HttpResponseMessage>();
        var arrived = new TaskCompletionSource();
        var sending = Answers(phone).ConfirmAsync(Ask(phone, Orders), _ =>
        {
            wire.OnRead = (ById + Id(Orders), () =>
            {
                arrived.TrySetResult();
                return held.Task;
            }
            );
            return Task.FromResult(true);
        });
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await DisconnectedAsync(phone.App);
        await Assert.That(phone.App.Connecting!.Reason).IsEqualTo("Your last answer to an approval was not sent.");
        held.SetResult(Json(File.ReadAllText(FileOf(Orders))));
        await sending;
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>Android stops the app while it waits: the next start removes everything, and says that nobody heard.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task An_app_that_ends_while_it_disconnects_is_disconnected_at_the_next_start(bool isLocked)
    {
        var wire = new Wire { Until = new TaskCompletionSource().Task };
        using var phone = await OpenAsync(wire, Orders);
        phone.App.Set(s => s with { AskFingerprint = isLocked });
        _ = Ask(phone, Orders);
        var sending = ConfirmAsync(phone);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        phone.App.Disconnect();
        await Assert.That(phone.HasToken).IsTrue();
        var next = phone.Again();
        await sending;
        await next.StartAsync();
        if (isLocked)
        {
            // Once more, from the lock.
            await Assert.That(next.Front).IsEqualTo(PhoneFront.Lock);
            next.Disconnect();
        }

        await Assert.That((next.Session, next.Front, next.Settings.Connection, phone.HasToken)).IsEqualTo((null, PhoneFront.Connecting, null, false));
        await Assert.That(next.Connecting!.Reason).IsEqualTo(PhoneApp.NotHeard);
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>A new token or another project, chosen while it waits, is what is wanted now: the end of the old answer removes nothing.</summary>
    [Test]
    [Arguments("token")]
    [Arguments("project")]
    [Arguments("saved")]
    public async Task What_is_chosen_while_it_waits_stays(string what)
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var phone = await OpenAsync(wire, Orders);
        _ = Ask(phone, Orders);
        var sending = ConfirmAsync(phone);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        phone.App.Disconnect();
        switch (what)
        {
            case "token":
                phone.App.PasteNewToken();
                break;
            case "project":
                phone.App.Projects.ChangeTeam(phone.Invented.Connection.ProjectId);
                break;
            default:
                await phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
                break;
        }

        var (connecting, session) = (phone.App.Connecting, phone.App.Session);
        until.SetResult();
        await sending;
        await Assert.That((phone.App.Connecting, phone.App.Session, phone.HasToken)).IsEqualTo((connecting, session, true));
        await Assert.That((phone.App.IsDisconnecting, phone.App.Settings.LeftUnheard)).IsEqualTo((false, false));
    }

    // Disconnects, and waits until connecting is on the screen.
    private static async Task DisconnectedAsync(PhoneApp app)
    {
        var isThere = new TaskCompletionSource();
        app.Changed += () =>
        {
            if (app.Front == PhoneFront.Connecting)
            {
                isThere.TrySetResult();
            }
        };
        app.Disconnect();
        await isThere.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static string FileOf(string which) => Path.Combine(InventedPhone.Fixtures("default"), "pipelines", $"approval-{which}.json");

    // What Azure DevOps answers an update with: the approval, changed.
    private static HttpResponseMessage Updated(string which, Action<JsonNode> change)
    {
        var approval = JsonNode.Parse(File.ReadAllText(FileOf(which)), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!;
        change(approval);
        return Json(new JsonObject { ["count"] = 1, ["value"] = new JsonArray(approval) }.ToJsonString());
    }

    // My step has my answer, also one that a group was asked for.
    private static void Mine(JsonNode approval, string status)
    {
        var mine = approval["steps"]![0]!;
        (mine["status"], mine["actualApprover"]) = (status, new JsonObject { ["id"] = "5a3c1e00-0000-4000-8000-000000000001", ["displayName"] = "Alex Example" });
    }
}
