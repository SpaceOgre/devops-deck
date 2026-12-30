using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Approving and rejecting, over the whole app without its screens; Android's question is the test's.</summary>
public sealed partial class ApprovalAnswerTests
{
    // web to Prod: which cannot be compared, so the environment is typed. orders-api to Test: a newer version, and two approvers.
    private const string Web = "a130";
    private const string Orders = "a131";
    private const string Others = "a115";
    private const string ById = "/_apis/pipelines/approvals/";

    private static readonly string _profile = File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"));

    /// <summary>What is sent, byte for byte, once; and that everything that showed it knows.</summary>
    [Test]
    [Arguments(true, "approved")]
    [Arguments(false, "rejected")]
    public async Task One_answer_is_sent_once_and_read_back(bool approves, string status)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Web);
        var session = phone.App.Session!;
        await session.MyRuns.RefreshAsync(pulled: true, Task.CompletedTask);
        await Assert.That(session.MyRuns.ShownApprovals.Select(a => a.Id)).Contains(Id(Web));
        var question = Ask(phone, Web, approves);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new ApprovalAskSheet(question));
        var asked = 0;
        await Answers(phone).ConfirmAsync(question, q =>
        {
            asked++;
            return Task.FromResult(q == question);
        });

        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Web, status)]);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new ApprovalScreen(Id(Web)));
        await Assert.That(phone.App.TakeWords()).IsEqualTo($"{(approves ? "Approved" : "Rejected")} Deploy to Prod of web Deploy release-20261214.2.");
        var page = session.Approval(Id(Web));
        await Assert.That((page.HasButtons, page.Shown!.MyAnswer, page.Shown.Status)).IsEqualTo(
            (false, approves ? ApproverStatus.Approved : ApproverStatus.Rejected, approves ? ApproverStatus.Approved : ApproverStatus.Rejected));
        await Assert.That(page.Warnings).IsEmpty();
        await Assert.That(session.MyRuns.ShownApprovals.Select(a => a.Id)).DoesNotContain(Id(Web));
        await Assert.That(session.Team!.Deployments!.WhoseIs(Id(Web))).IsNotEqualTo(ApprovalWaitsFor.Me);
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();

        // The list the phone kept does not bring it back at the next start.
        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Session!.MyRuns.ShownApprovals.Select(a => a.Id)).DoesNotContain(Id(Web));
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    public async Task What_the_page_and_the_question_say()
    {
        using var phone = await OpenAsync(new Wire(), Web);
        var page = Page(phone, Web);
        await Assert.That((page.Title, page.Approvals)).IsEqualTo(("web to Prod", "1 needed, yours"));
        await Assert.That(page.Cards.Single().Facts.Select(f => $"{f.Name} {f.Text} {f.Badge}")).IsEquivalentTo(["Runs now main @ 9a3b7d8 ", "Comes main @ 4e5f6a7 Not compared"]);
        await Assert.That(page.Warnings.Select(w => (w.Title, w.Run))).IsEquivalentTo([("It may be an older version.", (int?)null), ("There is a later run.", 9132)]);
        var approve = Ask(phone, Web);
        await Assert.That((approve.Title, approve.PromptTitle, approve.PromptText, approve.Name, approve.NameOf)).IsEqualTo(
            ("Approve Deploy to Prod?", "Approve Deploy to Prod", "web main @ 4e5f6a7", "Prod", "environment"));
        await Assert.That(approve.Replaces.Single()).IsEqualTo("Prod runs main @ 9a3b7d8 now. main @ 4e5f6a7 comes.");
        await Assert.That(approve.Words).StartsWith("Your approval completes it: Deploy to Prod starts on Prod");
        phone.App.Back();
        await Assert.That(Answers(phone).Asking).IsNull();
        var reject = Ask(phone, Web, approves: false);
        await Assert.That((reject.Title, reject.Name, reject.IsReady)).IsEqualTo(("Reject Deploy to Prod?", null, true));
        await Assert.That(reject.Words).Contains("the run ends as failed").And.Contains("One rejection is enough");
        await Assert.That(reject.Warnings.Select(w => w.Title)).IsEquivalentTo(["There is a later run."]);
    }

    /// <summary>It says so first, on the page and in the question, and the environment's name is typed for it.</summary>
    [Test]
    public async Task An_older_version_on_production_says_so_and_needs_the_name()
    {
        var wire = OlderOnProd();
        using var phone = await OpenAsync(wire, Others);
        var page = Page(phone, Others);
        await Assert.That(page.Cards.Single(c => c.Title.Contains("Prod", StringComparison.Ordinal)).Facts.Select(f => $"{f.Name} {f.Text} {f.Badge}"))
            .IsEquivalentTo(["Runs now v2.8.0 ", "Comes v2.7.1 Older"]);
        await Assert.That((page.Warnings[0].Title, page.Warnings[0].Text)).IsEqualTo(("This is an older version.", "Approving puts v2.7.1 back over v2.8.0 on Prod."));
        var question = Ask(phone, Others);
        question.Typed = "Test";
        await Assert.That((question.Name, question.NameOf, question.IsReady)).IsEqualTo(("Prod", "environment", false));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        question.Typed = "Prod";
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Others, "approved")]);
    }

    /// <summary>Not read is not the same as no target: it does not say that none covers it.</summary>
    [Test]
    [Arguments(500)]
    [Arguments(403)]
    public async Task Targets_that_could_not_be_read_are_not_called_missing(int status)
    {
        using var phone = await OpenAsync(new Wire { OnRead = ("tagFilters=Prod", () => Task.FromResult(Wire.Answered(status))) }, Orders);
        var page = Page(phone, Orders);
        await Assert.That((page.HasButtons, Answers(phone).Check(page).CanRun)).IsEqualTo((true, false));
        await Assert.That(page.Warnings).IsEmpty();
    }

    [Test]
    public async Task What_is_new_is_read_beside_it()
    {
        using var phone = await OpenAsync(new Wire(), Orders);
        var page = Page(phone, Orders);
        await Assert.That((page.Title, page.Approvals)).IsEqualTo(("orders-api to Test", "2 needed"));
        await Assert.That(page.Cards.Single().Facts.Select(f => $"{f.Name} {f.Text} {f.Badge}")).IsEquivalentTo(["Runs now v2.7.1 ", "Comes v2.8.0 Newer"]);
        await Assert.That(page.Warnings).IsEmpty();
        await Assert.That((page.News.Value!.Single().Running, page.News.Value!.Single().Coming)).IsEqualTo(("v2.7.1", "v2.8.0"));
        await Assert.That(page.News.Value!.Single().Items).IsNotEmpty();
        await Assert.That(Ask(phone, Orders).Name).IsNull();
    }

    /// <summary>The first of two approves: it still waits, for the other, and has no buttons.</summary>
    [Test]
    public async Task One_of_several_approvals_is_recorded_and_waits_for_the_others()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        await Assert.That(Ask(phone, Orders).Words).Contains("once 1 more approver approves");
        await ConfirmAsync(phone);
        var page = Page(phone, Orders);
        await Assert.That((page.HasButtons, page.Shown!.MyAnswer, page.Shown.Status)).IsEqualTo((false, ApproverStatus.Approved, ApproverStatus.Pending));
        await Assert.That(page.Approvals).Contains("1 of 2");
        await page.RefreshAsync();
        await Assert.That(Answers(phone).Check(page).CanRun).IsFalse();
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Orders, "approved")]);
    }

    /// <summary>Asked in order, and the one before me has not answered: there is nothing to tap.</summary>
    [Test]
    public async Task In_order_only_the_one_whose_turn_it_is_answers()
    {
        var wire = new Wire
        {
            Rewrite = (path, text) => Approval(path, text, Orders, a =>
            {
                a["executionOrder"] = "inSequence";
                (a["steps"]![0]!["order"], a["steps"]![0]!["status"]) = (2, "uninitiated");
            }),
        };
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        await Assert.That(page.HasButtons && Answers(phone).Check(page).CanRun).IsFalse();
        Answers(phone).Tap(page, approves: true);
        await Assert.That(Answers(phone).Asking).IsNull();
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task One_that_waits_for_others_has_no_buttons()
    {
        using var phone = await OpenAsync(new Wire(), Others);
        var page = Page(phone, Others);
        await Assert.That(page.Shown!.ForOthers).IsTrue();
        await Assert.That(page.HasButtons).IsFalse();
        await Assert.That(page.Address!.Query).IsEqualTo("?buildId=9115");
        Answers(phone).Tap(page, approves: true);
        await Assert.That(Answers(phone).Asking).IsNull();
    }

    /// <summary>Every tap twice, on the page, on the sheet, and after the answer.</summary>
    [Test]
    public async Task A_double_tap_answers_once()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        var question = Ask(phone, Orders);
        Answers(phone).Tap(Page(phone, Orders), approves: false);
        await Assert.That(Answers(phone).Asking).IsEqualTo(question);
        await Assert.That(phone.App.Navigation.Stack.Count(s => s.IsSheet)).IsEqualTo(1);
        var known = new TaskCompletionSource<bool>();
        var asked = 0;
        var first = Answers(phone).ConfirmAsync(question, Prompt);
        await Assert.That(Answers(phone).ConfirmAsync(question, Prompt).IsCompleted).IsTrue();
        known.SetResult(true);
        await Assert.That(known.TrySetResult(true)).IsFalse();
        await first;
        await Answers(phone).ConfirmAsync(question, Prompt);
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(wire.Written).HasSingleItem();

        Task<bool> Prompt(AnswerQuestion q)
        {
            asked++;
            return known.Task;
        }
    }

    /// <summary>Nobody was known: nothing goes, and the sheet with what was typed stays.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_question_of_the_phone_that_fails_sends_nothing(bool throws)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Web);
        var question = Ask(phone, Web);
        Answers(phone).Write(question, "Looks good");
        await Answers(phone).ConfirmAsync(question, _ => throws ? throw new InvalidOperationException("invented") : Task.FromResult(false));
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new ApprovalAskSheet(question));
        await Assert.That((question.Problem, question.Comment, question.Typed)).IsEqualTo(("Nothing was sent: the phone did not say who you are.", "Looks good", "Prod"));

        // The next try asks again.
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Web, "approved", "Looks good")]);
    }

    /// <summary>A yes that comes after the app was left, locked, disconnected, or sent elsewhere is nobody's.</summary>
    [Test]
    [Arguments("left")]
    [Arguments("locked")]
    [Arguments("back")]
    [Arguments("link")]
    [Arguments("disconnected")]
    [Arguments("profile")]
    public async Task A_late_yes_sends_nothing(string how)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        phone.App.Set(s => s with { AskFingerprint = how == "locked" });
        var answers = Answers(phone);
        var question = Ask(phone, Orders);
        await answers.ConfirmAsync(question, _ =>
        {
            switch (how)
            {
                case "left":
                    phone.App.Left();
                    phone.App.Returned();
                    break;
                case "locked":
                    phone.App.Left();
                    phone.Wait(600);
                    phone.App.Returned();
                    break;
                case "back":
                    phone.App.Back();
                    break;
                case "link":
                    phone.App.Navigation.Arrive(new WorkItemScreen(4101), startsApp: false);
                    break;
                case "disconnected":
                    phone.App.Disconnect();
                    break;
                default:
                    phone.App.Profiles.Remove(phone.App.Settings.Connection!.ProjectId);
                    break;
            }

            return Task.FromResult(true);
        });

        // Without its profile the targets it was confirmed with are not known any more; the others stop at once.
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(answers.IsBusy).IsFalse();
    }

    /// <summary>The app is left between the yes and the sending, while everything is read again.</summary>
    [Test]
    public async Task Left_while_it_is_read_again_nothing_goes()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        var question = Ask(phone, Orders);
        var isStored = false;
        phone.Keys.Made = () => isStored = true;
        await Answers(phone).ConfirmAsync(question, _ =>
        {
            wire.OnRead = (ById + Id(Orders), () =>
            {
                wire.OnRead = null;
                phone.App.Left();
                phone.App.Returned();
                return Task.FromResult(Json(File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "pipelines", "approval-a131.json"))));
            }
            );
            return Task.FromResult(true);
        });
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(isStored).IsFalse();
        await Assert.That(Answers(phone).WordsOf(Id(Orders))).IsEqualTo(AnswerPermission.GoneWords);
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
        await Assert.That(Answers(phone).Check(Page(phone, Orders)).CanRun).IsTrue();
    }

    [Test]
    public async Task A_permission_is_for_one_answer_to_one_approval_once_and_soon()
    {
        var clock = new HandClock();
        await Assert.That(Given().TryUse(Id(Orders), ApprovalStatus.Approved)).IsFalse();
        await Assert.That(Given().TryUse(Id(Web), ApprovalStatus.Rejected)).IsFalse();
        var used = Given();
        await Assert.That(used.TryUse(Id(Web), ApprovalStatus.Approved)).IsTrue();
        await Assert.That(used.TryUse(Id(Web), ApprovalStatus.Approved)).IsFalse();
        var wrong = Given();
        await Assert.That(wrong.TryUse(Id(Orders), ApprovalStatus.Approved) || wrong.TryUse(Id(Web), ApprovalStatus.Approved)).IsFalse();
        var over = Given();
        over.End();
        await Assert.That(over.TryUse(Id(Web), ApprovalStatus.Approved)).IsFalse();
        var late = Given();
        clock.Now += (long)AnswerPermission.GoodFor.TotalMilliseconds;
        await Assert.That(late.TryUse(Id(Web), ApprovalStatus.Approved)).IsFalse();

        AnswerPermission Given() => new(Id(Web), ApprovalStatus.Approved, clock);
    }

    /// <summary>Two are open, one over the other: each answer is its own, with a yes of its own.</summary>
    [Test]
    public async Task Two_approvals_are_answered_one_by_one()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        var first = Ask(phone, Orders);
        phone.App.Back();
        await OpenPageAsync(phone, Web);
        var second = Ask(phone, Web, approves: false);
        var asked = new List<string>();
        await Answers(phone).ConfirmAsync(first, Prompt);
        await Assert.That(wire.Written).IsEmpty();
        await Answers(phone).ConfirmAsync(second, Prompt);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Web, "rejected")]);
        phone.App.Back();
        _ = Ask(phone, Orders);
        await Answers(phone).ConfirmAsync(Answers(phone).Asking!, Prompt);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Web, "rejected"), Sent(Orders, "approved")]);
        await Assert.That(asked).IsEquivalentTo(["Reject Deploy to Prod", "Approve Deploy to Test"]);

        Task<bool> Prompt(AnswerQuestion q)
        {
            asked.Add(q.PromptTitle);
            return Task.FromResult(true);
        }
    }

    /// <summary>What changed between the page and the sending: nothing is sent, and it says why.</summary>
    [Test]
    [Arguments("answered by me elsewhere", "You already answered it")]
    [Arguments("rejected by another", "It is no longer pending")]
    [Arguments("timed out", "It is no longer pending")]
    [Arguments("for others now", "It does not wait for you")]
    [Arguments("another instruction", "what you were told has changed")]
    [Arguments("another version runs", "")]
    [Arguments("a newer run came", "")]
    [Arguments("the approval cannot be read", "it could not be read again just before")]
    [Arguments("a runs list cannot be read", "it could not be read again just before")]
    [Arguments("the unfinished runs cannot be read", "could not be read again in full")]
    [Arguments("the run cannot be read", "it could not be read again just before")]
    [Arguments("the stage cannot be read", "could not be read again in full")]
    public async Task What_changed_before_it_is_sent_stops_it(string what, string why)
    {
        foreach (var approves in new[] { true, false })
        {
            var wire = new Wire();
            using var phone = await OpenAsync(wire, Orders);
            var question = Ask(phone, Orders, approves);
            await Answers(phone).ConfirmAsync(question, _ =>
            {
                Change(wire, what);
                return Task.FromResult(true);
            });
            await Assert.That(wire.Written).IsEmpty().Because(what);
            var said = Answers(phone).WordsOf(Id(Orders));
            await Assert.That(said).StartsWith("Nothing was sent").Because(what);
            await Assert.That(said!.Contains(why, StringComparison.OrdinalIgnoreCase)).IsTrue().Because($"{what}: {said}");
            await Assert.That(phone.App.Navigation.Top).IsEqualTo(new ApprovalScreen(Id(Orders)));
            await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
        }
    }

    /// <summary>Whatever could not be read when the page was opened: both buttons are there, off, with the reason.</summary>
    [Test]
    [Arguments("a runs list cannot be read", "could not be read, so the app does not know what this would replace")]
    [Arguments("the unfinished runs cannot be read", "could not be read, so the app does not know what this would replace")]
    [Arguments("the run that runs there cannot be read", "could not be read, so the app does not know what this would replace")]
    [Arguments("the stage cannot be read", "could not be read")]
    [Arguments("the runs are refused", "")]
    public async Task Nothing_is_answered_blind(string what, string why)
    {
        var wire = new Wire();
        Change(wire, what);
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        await Assert.That(page.HasButtons).IsTrue().Because(what);
        var check = Answers(phone).Check(page);
        await Assert.That(check.CanRun).IsFalse().Because(what);
        await Assert.That(check.Reason).Contains(why).Because(what);
        Answers(phone).Tap(page, approves: true);
        Answers(phone).Tap(page, approves: false);
        await Assert.That(Answers(phone).Asking).IsNull();
        (wire.OnRead, wire.Rewrite) = (null, null);
        await page.RefreshAsync();
        await Assert.That(Answers(phone).Check(page).CanRun).IsTrue().Because($"{what}: {Answers(phone).Check(page).Reason}");
    }

    /// <summary>Nothing is known of it: there is no button at all, and the browser is there once its run is known.</summary>
    [Test]
    public async Task One_that_could_not_be_read_has_no_buttons()
    {
        var wire = new Wire();
        Change(wire, "the run cannot be read");
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        await Assert.That((page.HasButtons, page.Shown, Answers(phone).Check(page).CanRun)).IsEqualTo((false, null, false));
        await Assert.That(page.Read.Trouble).IsNotNull();
    }

    /// <summary>An old read, and one that is under way, are no ground for an answer: a tap reads it again.</summary>
    [Test]
    public async Task An_old_read_is_read_again_before_it_can_be_answered()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        page.Read.Outdate(null);
        await Assert.That(Answers(phone).Check(page).CanRun).IsFalse();
        var held = new TaskCompletionSource<HttpResponseMessage>();
        wire.OnRead = (ById + Id(Orders), () => held.Task);
        Answers(phone).Tap(page, approves: true);
        await Assert.That(Answers(phone).Asking).IsNull();
        await Assert.That(Answers(phone).Check(page).Reason).IsEqualTo("It is being read.");
        wire.OnRead = null;
        held.SetResult(Wire.Answered(500));
        await page.OpenAsync();
        await page.RefreshAsync();
        await Assert.That(Answers(phone).Check(page).CanRun).IsTrue();

        // The deployments alone, from another page: what they said is not of this approval's read.
        phone.App.Session!.Team!.Deployments!.Outdate();
        await Assert.That(Answers(phone).Check(page).CanRun).IsFalse();
    }

    /// <summary>Whatever Azure DevOps says: it went once, and is not shown as answered.</summary>
    [Test]
    [Arguments(400, "Nothing was sent", false)]
    [Arguments(401, null, false)]
    [Arguments(403, null, false)]
    [Arguments(203, null, false)]
    [Arguments(404, "", false)]
    [Arguments(409, "", false)]
    [Arguments(429, "", false)]
    [Arguments(302, "", true)]
    [Arguments(408, "", true)]
    [Arguments(500, "", true)]
    [Arguments(503, "", true)]
    public async Task An_answer_that_is_no_yes(int status, string? words, bool mayHaveArrived)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire, Orders);
        Answers(phone).Write(Ask(phone, Orders), "Ship it");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Orders, "approved", "Ship it")]);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(words is null ? new ApprovalRefusedSheet(Id(Orders)) : new ApprovalScreen(Id(Orders)));

        // It was read after that and still waits: it is offered again, never sent again, and the comment is there.
        var page = Page(phone, Orders);
        await Assert.That(page.Shown!.MyAnswer).IsNull();
        await Assert.That(Answers(phone).Check(page).CanRun).IsTrue();
        var said = Answers(phone).WordsOf(Id(Orders));
        await Assert.That(said).IsNotNull();
        await Assert.That(said!.Contains("may yet arrive", StringComparison.Ordinal)).IsEqualTo(mayHaveArrived).Because(said);
        if (words is null)
        {
            phone.App.Back();
        }

        await Assert.That(Ask(phone, Orders).Comment).IsEqualTo("Ship it");
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    [Arguments(HttpRequestError.NameResolutionError, false)]
    [Arguments(HttpRequestError.ConnectionError, false)]
    [Arguments(HttpRequestError.ResponseEnded, true)]
    [Arguments(HttpRequestError.Unknown, true)]
    public async Task A_connection_that_was_not_there_and_one_that_broke(HttpRequestError error, bool mayHaveArrived)
    {
        var wire = new Wire();
        wire.Answer = _ =>
        {
            wire.OnRead = (ById + Id(Orders), () => throw new HttpRequestException(HttpRequestError.ConnectionError));
            throw new HttpRequestException(error);
        };
        using var phone = await OpenAsync(wire, Orders);
        _ = Ask(phone, Orders);
        await ConfirmAsync(phone);
        var page = Page(phone, Orders);

        // Not read since: off either way, and only one of them says that it may have been sent.
        await Assert.That(Answers(phone).IsUnsure(page.Id)).IsEqualTo(mayHaveArrived);
        await Assert.That(Answers(phone).WordsOf(page.Id)!.StartsWith("It may have been sent", StringComparison.Ordinal)).IsEqualTo(mayHaveArrived);
        await Assert.That(Answers(phone).Check(page).CanRun).IsEqualTo(!mayHaveArrived);
        wire.OnRead = null;
        await page.RefreshAsync();
        await Assert.That(Answers(phone).Check(page).CanRun).IsTrue();
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    public async Task Without_a_network_nothing_was_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        await Answers(phone).ConfirmAsync(Ask(phone, Orders), _ =>
        {
            phone.Invented.Pretends = Pretend.NoNetwork;
            return Task.FromResult(true);
        });
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Answers(phone).WordsOf(Id(Orders))).StartsWith("Nothing was sent");
    }

    /// <summary>It arrived, and its answer was lost: the read after it finds it, and nothing goes again.</summary>
    [Test]
    public async Task One_whose_answer_is_lost_is_read_and_never_sent_again()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Web);
        _ = Ask(phone, Web);
        phone.Invented.Pretends = Pretend.BreaksWhileSending;
        await ConfirmAsync(phone);
        var page = Page(phone, Web);
        await Assert.That((page.Shown!.MyAnswer, page.HasButtons, Answers(phone).WordsOf(page.Id))).IsEqualTo((ApproverStatus.Approved, false, null));
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>Android stops the app while an answer is on its way: the next start says so once, asks and sends nothing, and the page is off until it is read.</summary>
    [Test]
    public async Task An_app_that_ends_while_sending_says_so_at_the_next_start()
    {
        var wire = new Wire { Until = new TaskCompletionSource().Task };
        using var phone = await OpenAsync(wire, Orders);
        var question = Ask(phone, Orders);
        Answers(phone).Write(question, "Ship it");
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain("AskSheet").And.DoesNotContain("Ship it");
        var sending = ConfirmAsync(phone);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(Answers(phone).Check(Page(phone, Orders)).Reason).IsEqualTo("Your answer is being sent.");
        await Assert.That(PlainText.Find(phone.Folder, "Ship it").Found).IsEmpty();
        var next = phone.Again();
        await sending;
        await next.StartAsync();
        await Assert.That(next.TakeWords()).IsEqualTo("The app did not hear whether your last answer to an approval arrived. Look at the run before you answer again.");
        await Assert.That(next.TakeWords()).IsNull();
        next.Navigation.Push(new ApprovalScreen(Id(Orders)));
        var page = next.Session!.Approval(Id(Orders));
        await Assert.That((next.Session.Answers.Asking, next.Session.Answers.Check(page).CanRun)).IsEqualTo((null, false));
        await Assert.That(next.Session.Answers.IsUnsure(page.Id)).IsTrue();
        wire.OnRead = (ById + Id(Orders), () => Task.FromResult(Wire.Answered(500)));
        await page.OpenAsync();
        await Assert.That(next.Session.Answers.Check(page).CanRun).IsFalse();
        wire.OnRead = null;
        await page.RefreshAsync();
        await Assert.That(next.Session.Answers.Check(page).CanRun).IsTrue();
        await Assert.That(next.Session.Answers.WordsOf(page.Id)).Contains("may yet arrive");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The next start could not know that it may have been sent, so it is not.</summary>
    [Test]
    public async Task One_that_cannot_be_stored_first_is_not_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        _ = Ask(phone, Orders);
        phone.Keys.Made = () => throw new TokenKeyException("no");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Answers(phone).WordsOf(Id(Orders))).StartsWith("Nothing was sent: the phone could not store");
        phone.Keys.Made = null;
        _ = Ask(phone, Orders);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>A read of the approval that was begun before the answer has it as waiting: it does not bring it back.</summary>
    [Test]
    public async Task A_read_from_before_the_answer_does_not_bring_it_back()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Web);
        var session = phone.App.Session!;
        var held = new TaskCompletionSource<HttpResponseMessage>();
        var question = Ask(phone, Web);
        wire.Answer = request =>
        {
            wire.OnRead = ("approvals?state=pending", () => held.Task);
            _ = session.MyRuns.RefreshAsync(pulled: true, Task.CompletedTask);
            wire.OnRead = null;
            return Updated(Web, static a => Mine(a, "approved"));
        };
        await Answers(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        held.SetResult(Json(File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "pipelines", "approvals-pending.json"))));
        await session.MyRuns.RefreshAsync(pulled: true, Task.CompletedTask);
        await Assert.That(session.MyRuns.ShownApprovals.Select(a => a.Id)).DoesNotContain(Id(Web));

        // The page itself was read again, and its read still says it waits: Azure DevOps took the answer, so it is not asked twice.
        var page = Page(phone, Web);
        await Assert.That((page.HasButtons, Answers(phone).Check(page).CanRun)).IsEqualTo((false, false));
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    public async Task A_phone_without_a_screen_lock_answers_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        phone.HasScreenLock = false;
        var page = Page(phone, Orders);
        await Assert.That(Answers(phone).Check(page).Reason).IsEqualTo(ApprovalAnswers.Refusal(InventedApp.NoLock));
        Answers(phone).Tap(page, approves: true);
        await Assert.That(Answers(phone).Asking).IsNull();
        await Assert.That(page.Address).IsNotNull();

        // Taken away while the sheet is open.
        phone.HasScreenLock = true;
        var question = Ask(phone, Orders);
        phone.HasScreenLock = false;
        await Answers(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(question.Problem).IsEqualTo(ApprovalAnswers.Refusal(InventedApp.NoLock));
    }

    /// <summary>The name is typed as the desktop's dialogs take it, for an approval only.</summary>
    [Test]
    public async Task The_name_is_typed_before_what_cannot_be_compared()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Web);
        Answers(phone).Tap(Page(phone, Web), approves: true);
        var question = Answers(phone).Asking!;
        foreach (var typed in new[] { "", "Pro", "Test", "Prod x" })
        {
            question.Typed = typed;
            await Assert.That(question.IsReady).IsFalse().Because(typed);
            await Answers(phone).ConfirmAsync(question, _ => throw new InvalidOperationException("asked"));
        }

        await Assert.That(question.Problem).IsNull();
        question.Typed = "Prod";
        await Assert.That(question.IsReady).IsTrue();
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Without a team profile nothing says what is replaced: the stage is typed, and nothing is read of targets.</summary>
    [Test]
    public async Task Without_a_profile_the_stage_is_typed()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Web, profile: null);
        var page = Page(phone, Web);
        await Assert.That((page.Title, page.Cards.Count)).IsEqualTo(("web Deploy to Prod", 0));
        await Assert.That(page.Warnings.Select(w => w.Title)).IsEquivalentTo(["What it replaces is not known.", "There is a later run."]);
        await Assert.That(wire.Read.Count(r => r.Contains("statusFilter", StringComparison.Ordinal))).IsEqualTo(0);
        var question = Ask(phone, Web);
        await Assert.That((question.Name, question.NameOf)).IsEqualTo(("Deploy to Prod", "stage"));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Web, "approved")]);
        await Assert.That(page.HasButtons).IsFalse();
    }

    /// <summary>A pipeline without stages of its own: the stage is never named, so the pipeline is.</summary>
    [Test]
    public async Task At_the_stage_that_is_never_shown_the_pipeline_is_typed()
    {
        var wire = new Wire
        {
            Rewrite = static (path, text) => path.Contains("/builds/9131/timeline", StringComparison.Ordinal)
                ? text.Replace("\"deploy_test\"", "\"__default\"", StringComparison.Ordinal).Replace("\"Deploy to Test\"", "\"__default\"", StringComparison.Ordinal)
                : text,
        };
        using var phone = await OpenAsync(wire, Orders, profile: null);
        await Assert.That(Page(phone, Orders).Shown!.IsAtImplicitStage).IsTrue();
        var question = Ask(phone, Orders);
        await Assert.That((question.Name, question.NameOf)).IsEqualTo(("orders-api Deploy", "pipeline"));
        await Assert.That($"{question.Title} {question.Words} {question.PromptTitle} {question.PromptText}").DoesNotContain("__default");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>One stage deploys two apps: both are said, and the one name that is asked for is of both.</summary>
    [Test]
    public async Task Several_targets_are_all_said()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Web, _profile.Replace(
            """{ "app": "web", "environment": "Prod", "pipelines": [50], "stage": "deploy_prod", "source": "branch" },""",
            """{ "app": "web", "environment": "Prod", "pipelines": [50], "stage": "deploy_prod", "source": "branch" }, { "app": "web admin", "environment": "Prod", "pipelines": [50], "stage": "deploy_prod", "source": "branch" },""",
            StringComparison.Ordinal));
        var page = Page(phone, Web);
        await Assert.That(page.Cards.Select(c => c.Title)).IsEquivalentTo(["What happens to web on Prod", "What happens to web admin on Prod"]);
        var question = Ask(phone, Web);
        await Assert.That(question.Replaces.Count).IsEqualTo(2);
        await Assert.That(question.Name).IsEqualTo("Prod");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>A comment goes with the answer, and one that was not sent is there again, encrypted on the phone until then.</summary>
    [Test]
    public async Task A_comment_goes_along_and_is_kept_until_then()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Web);
        Answers(phone).Write(Ask(phone, Web, approves: false), "Wait for the \"hotfix\"\nand ask");
        phone.App.Left();
        await Assert.That(phone.App.Texts.Flush()).IsTrue();
        await Assert.That(PlainText.Find(phone.Folder, "hotfix").Found).IsEmpty();
        phone.Again();
        await phone.App.StartAsync();
        await OpenPageAsync(phone, Web);
        await Assert.That(Ask(phone, Web, approves: false).Comment).IsEqualTo("Wait for the \"hotfix\"\nand ask");
        await ConfirmAsync(phone);
        var body = JsonNode.Parse(wire.Written.Single().Split(' ', 3)[2])![0]!;
        await Assert.That((string?)body["comment"]).IsEqualTo("Wait for the \"hotfix\"\nand ask");
        await Assert.That(phone.App.Texts.Flush()).IsTrue();
        await Assert.That(phone.App.Session!.Approval(Id(Web)).Shown!.MyAnswer).IsEqualTo(ApproverStatus.Rejected);
    }

    /// <summary>A comment on a work item is on its way: the answer waits for another tap, and nothing of it goes.</summary>
    [Test]
    public async Task None_goes_while_another_write_is_on_its_way()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire, Orders);
        var comment = phone.App.Session!.Comment(new CommentScreen(CommentOn.WorkItem, 4101));
        await comment.OpenAsync();
        comment.Write("Hello");
        var question = Ask(phone, Orders);
        var sending = comment.SendAsync();
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await Answers(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That(Answers(phone).WordsOf(Id(Orders))).StartsWith("Nothing was sent: a comment or a change is on its way.");
        answer.SetResult();
        await sending;
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>Opening, coming back, reading again and a restart, with a question that is open.</summary>
    [Test]
    public async Task Nothing_but_a_tap_sends()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        _ = Ask(phone, Orders);
        phone.App.Left();
        phone.App.Returned();
        await Page(phone, Orders).RefreshAsync();
        var saved = phone.App.Navigation.Save();
        await Assert.That(saved).Contains(Id(Orders).ToString());
        var next = phone.Again();
        await next.StartAsync();
        next.Navigation.Restore(saved);
        await Assert.That(next.Navigation.Top).IsEqualTo(new ApprovalScreen(Id(Orders)));
        await next.Session!.Approval(Id(Orders)).OpenAsync();
        await Assert.That(next.Session.Answers.Asking).IsNull();
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task A_token_that_may_not_answer_is_told_what_to_tick()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(403) };
        using var phone = await OpenAsync(wire, Orders);
        _ = Ask(phone, Orders);
        await ConfirmAsync(phone);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new ApprovalRefusedSheet(Id(Orders)));
        await Assert.That(string.Join(' ', WriteScopes.Needed)).Contains("Pipeline Resources: Use").And.DoesNotContain("execute");
    }

    private static void Change(Wire wire, string what)
    {
        switch (what)
        {
            case "answered by me elsewhere":
                wire.Rewrite = (path, text) => Approval(path, text, Orders, a => (a["steps"]![0]!["status"], a["steps"]![0]!["actualApprover"]) = ("approved", a["steps"]![0]!["assignedApprover"]!.DeepClone()));
                break;
            case "rejected by another":
                wire.Rewrite = (path, text) => Approval(path, text, Orders, a => (a["status"], a["steps"]![1]!["status"]) = ("rejected", "rejected"));
                break;
            case "timed out":
                wire.Rewrite = (path, text) => Approval(path, text, Orders, a => a["status"] = "timedOut");
                break;
            case "for others now":
                wire.Rewrite = (path, text) => Approval(path, text, Orders, a => a["steps"]![0]!["assignedApprover"] = a["steps"]![1]!["assignedApprover"]!.DeepClone());
                break;
            case "another instruction":
                wire.Rewrite = (path, text) => Approval(path, text, Orders, a => a["instructions"] = "Do not approve before noon.");
                break;
            case "another version runs":
                wire.Rewrite = static (path, text) => path.Contains("/builds?", StringComparison.Ordinal) ? text.Replace("refs/tags/v2.7.1", "refs/tags/v2.9.0", StringComparison.Ordinal) : text;
                break;
            case "a newer run came":
                wire.Rewrite = static (path, text) => path.Contains("definitions=51&", StringComparison.Ordinal) || path.Contains("/builds?", StringComparison.Ordinal) ? WithNewerRun(text) : text;
                break;
            case "the approval cannot be read":
                wire.OnRead = (ById + Id(Orders), () => Task.FromResult(Wire.Answered(500)));
                break;
            case "a runs list cannot be read":
                wire.OnRead = ("tagFilters=Prod", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the unfinished runs cannot be read":
                wire.OnRead = ("statusFilter=notStarted", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the run that runs there cannot be read":
                wire.OnRead = ("/builds/9119/timeline", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the run cannot be read":
                wire.OnRead = ("buildIds=9131", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the stage cannot be read":
                wire.OnRead = ("/builds/9131/timeline", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the runs are refused":
                wire.OnRead = ("tagFilters=Prod", () => Task.FromResult(Wire.Answered(403)));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(what), what, null);
        }
    }

    // The same run again, a version later and another number, at the head of whatever list has it.
    private static string WithNewerRun(string text)
    {
        var read = JsonNode.Parse(text)!;
        if (read["value"] is JsonArray runs && runs.FirstOrDefault(r => (int?)r!["id"] == 9131) is { } run)
        {
            var newer = run.DeepClone();
            (newer["id"], newer["buildNumber"], newer["sourceBranch"], newer["queueTime"]) = (9119, "20261214.9", "refs/tags/v2.8.1", "2026-12-14T08:55:00Z");
            foreach (var old in runs.Where(r => (int?)r!["id"] == 9119).ToList())
            {
                runs.Remove(old);
            }

            runs.Insert(0, newer);
        }

        return read.ToJsonString();
    }

    // v2.7.1 waits for me at Prod, which runs v2.8.0.
    private static Wire OlderOnProd() => new()
    {
        Rewrite = static (path, text) =>
        {
            if (path.Contains("/builds?", StringComparison.Ordinal) && JsonNode.Parse(text) is { } read && read["value"] is JsonArray runs)
            {
                foreach (var run in runs.Where(r => (int?)r!["id"] == 9119))
                {
                    run!["sourceBranch"] = "refs/tags/v2.8.0";
                }

                return read.ToJsonString();
            }

            return Approval(path, text, Others, static a => a["steps"]![0]!["assignedApprover"]!["id"] = "5a3c1e00-0000-4000-8000-000000000001");
        },
    };

    private static string Approval(string path, string text, string which, Action<JsonNode> change)
    {
        if (!path.Contains(ById + Id(which), StringComparison.Ordinal))
        {
            return text;
        }

        var approval = JsonNode.Parse(text)!;
        change(approval);
        return approval.ToJsonString();
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private static async Task<InventedApp> OpenAsync(Wire wire, string which) => await OpenAsync(wire, which, _profile);

    private static async Task<InventedApp> OpenAsync(Wire wire, string which, string? profile)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        if (profile is not null)
        {
            phone.App.Profiles.Choose("team.json", Encoding.UTF8.GetBytes(profile));
        }

        await OpenPageAsync(phone, which);
        return phone;
    }

    private static Task OpenPageAsync(InventedApp phone, string which)
    {
        phone.App.Navigation.Push(new ApprovalScreen(Id(which)));
        return Page(phone, which).OpenAsync();
    }

    private static Guid Id(string which) => Guid.Parse($"5a3c1e00-0000-4000-8000-00000000{which}");

    private static ApprovalAnswers Answers(InventedApp phone) => phone.App.Session!.Answers;

    private static ApprovalPage Page(InventedApp phone, string which) => phone.App.Session!.Approval(Id(which));

    // The tap, with whatever name it asks for typed.
    private static AnswerQuestion Ask(InventedApp phone, string which, bool approves = true)
    {
        Answers(phone).Tap(Page(phone, which), approves);
        var question = Answers(phone).Asking ?? throw new InvalidOperationException($"Not asked: {Answers(phone).Check(Page(phone, which)).Reason}");
        question.Typed = question.Name ?? string.Empty;
        return question;
    }

    private static Task ConfirmAsync(InventedApp phone) => Answers(phone).ConfirmAsync(Answers(phone).Asking!, _ => Task.FromResult(true));

    private static string Sent(string which, string status, string? comment = null) =>
        $$"""PATCH /fabrikam-sample/Sample%20Project/_apis/pipelines/approvals?api-version=7.1 [{"approvalId":"{{Id(which)}}","status":"{{status}}"{{(comment is null ? string.Empty : $",\"comment\":\"{comment}\"")}}}]""";

    private sealed class HandClock : TimeProvider
    {
        internal long Now { get; set; }

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Now;
    }
}
