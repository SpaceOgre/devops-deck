using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>What the page of an approval says, and when it says nothing.</summary>
public sealed partial class ApprovalAnswerTests
{
    // In the address of one of the runs lists of the deployments, and of no other read.
    private const string OfDeployments = "tagFilters=Prod";

    /// <summary>What an earlier read said of the targets is not what runs now: not while it is read again, nor after that failed.</summary>
    [Test]
    [Arguments(429)]
    [Arguments(403)]
    [Arguments(500)]
    [Arguments(0)]
    public async Task What_runs_now_is_said_only_from_a_read_of_now(int status)
    {
        var wire = OlderOnProd();
        using var phone = await OpenAsync(wire, Others);
        var page = Page(phone, Others);
        var title = page.Title;
        await Assert.That((page.Cards.Count > 0, page.Warnings.Count > 0)).IsEqualTo((true, true));
        var held = new TaskCompletionSource<HttpResponseMessage>();
        var arrived = new TaskCompletionSource();
        wire.OnRead = (OfDeployments, HeldAsync);
        var reading = page.RefreshAsync();
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await SaysNothingOfTargetsAsync();
        await Assert.That((page.IsBeingRead, page.WhyNotRead)).IsEqualTo((true, "It is being read."));
        if (status == 0)
        {
            held.SetException(new HttpRequestException(HttpRequestError.ConnectionError));
        }
        else
        {
            held.SetResult(Wire.Answered(status));
        }

        await reading;
        await SaysNothingOfTargetsAsync();
        await Assert.That(page.IsBeingRead).IsFalse();
        await Assert.That(page.WhyNotRead).Contains(status == 403 ? "is not known" : "does not know what this would replace");
        wire.OnRead = null;
        await page.RefreshAsync();
        await Assert.That(page.Cards).IsNotEmpty();

        Task<HttpResponseMessage> HeldAsync()
        {
            arrived.TrySetResult();
            return held.Task;
        }

        async Task SaysNothingOfTargetsAsync()
        {
            await Assert.That(page.Cards).IsEmpty();
            await Assert.That(page.Warnings.Select(w => w.Title)).DoesNotContain("This is an older version.").And.DoesNotContain("It may be an older version.");
            await Assert.That(ApprovalWords.Replaces(page.Shown!)).IsEmpty();
            await Assert.That((page.ShowsNews, page.Title)).IsEqualTo((false, title));
        }
    }

    /// <summary>Its own read fails while the deployments stand: nothing is being read, and the page does not say so.</summary>
    [Test]
    public async Task A_failed_read_of_the_approval_does_not_wait_for_ever()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        Change(wire, "the approval cannot be read");
        await page.RefreshAsync();
        await Assert.That((page.IsBeingRead, page.Cards.Count, Answers(phone).Check(page).CanRun)).IsEqualTo((false, 0, false));
        await Assert.That(page.WhyNotRead).StartsWith("It could not be read again.");
    }

    /// <summary>A guard has a title of its own kind: one the profile does not allow is not thereby older.</summary>
    [Test]
    public async Task What_the_profile_does_not_allow_is_not_called_older()
    {
        var profile = _profile.Replace("""["Test", "Prod", "Demo"] },""", """["Prod", "Demo"] },""", StringComparison.Ordinal)
            .Replace("\"environments\": [\"Test\"], \"parts\":", "\"environments\": [\"Demo\"], \"parts\":", StringComparison.Ordinal);
        using var phone = await OpenAsync(new Wire(), Orders, profile);
        var page = Page(phone, Orders);
        await Assert.That(page.Cards.Single().Facts[1].Badge).IsEqualTo("Newer");
        await Assert.That(page.Warnings.Select(w => (w.Title, w.Text))).IsEquivalentTo([("The team profile does not allow it.", "The profile does not allow this tag for Test.")]);
    }

    /// <summary>No target waits for it although its pipeline deploys: that is what is said, not that it is older.</summary>
    [Test]
    public async Task One_that_no_target_waits_for_says_that_what_it_replaces_is_not_known()
    {
        using var phone = await OpenAsync(new Wire(), Orders, _profile.Replace("\"stage\": \"deploy_test\"", "\"stage\": \"another\"", StringComparison.Ordinal));
        var page = Page(phone, Orders);
        await Assert.That(page.Warnings.Select(w => w.Title)).IsEquivalentTo(["What it replaces is not known."]);
        await Assert.That(page.Warnings[0].Text).StartsWith("None of the profile's deploy targets waits for this approval");
        await Assert.That(Ask(phone, Orders).Name).IsEqualTo("Deploy to Test");
    }

    /// <summary>Not production, so no name is typed: the question says it all the same, not the badge alone.</summary>
    [Test]
    public async Task Not_comparable_elsewhere_than_on_production_is_said_too()
    {
        using var phone = await OpenAsync(new Wire(), Web, _profile.Replace(", \"production\": true", string.Empty, StringComparison.Ordinal));
        var question = Ask(phone, Web);
        await Assert.That(question.Name).IsNull();
        var warning = question.Warnings.Single(w => w.Title == "It may be an older version.");
        await Assert.That(warning.Text).IsEqualTo("main @ 4e5f6a7 could not be compared with what web on Prod runs now, main @ 9a3b7d8: it may be older.");
    }

    /// <summary>How it ended comes before what I answered.</summary>
    [Test]
    [Arguments("rejected", "It was rejected by Sam Sample", StatusKind.Failed)]
    [Arguments("timedOut", "It timed out", StatusKind.Neutral)]
    [Arguments("canceled", "It was cancelled", StatusKind.Neutral)]
    [Arguments("approved", "Approved by you", StatusKind.Succeeded)]
    [Arguments("pending", "Approved by you, waits for others", StatusKind.Waiting)]
    public async Task How_it_ended_comes_before_my_answer(string status, string state, StatusKind mark)
    {
        var wire = new Wire
        {
            Rewrite = (path, text) => Approval(path, text, Orders, a =>
            {
                var (mine, other) = (a["steps"]![0]!, a["steps"]![1]!);
                (mine["status"], mine["actualApprover"]) = ("approved", mine["assignedApprover"]!.DeepClone());
                (a["status"], other["status"]) = (status, status == "rejected" ? "rejected" : "pending");
                (other["assignedApprover"]!["displayName"], other["assignedApprover"]!["isContainer"]) = ("Sam Sample", false);
            }),
        };
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        await Assert.That((page.State, page.Status, page.HasButtons)).IsEqualTo((state, mark, false));
    }

    /// <summary>Nothing was deployed, so what ran there still does; only an approval replaces it.</summary>
    [Test]
    [Arguments(true, "Ran before v2.7.1", "Comes v2.8.0")]
    [Arguments(false, "Runs now v2.7.1", "Does not come v2.8.0")]
    public async Task What_was_rejected_replaced_nothing(bool approves, string now, string comes)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders, _profile);
        var page = Page(phone, Orders);
        _ = Ask(phone, Orders, approves);
        if (approves)
        {
            // The other approver has as well.
            wire.Answer = _ =>
            {
                wire.Rewrite = (path, text) => Approval(path, text, Orders, a => a["status"] = "approved");
                return Updated(Orders, static a =>
                {
                    Mine(a, "approved");
                    a["status"] = "approved";
                });
            };
        }

        await ConfirmAsync(phone);
        await Assert.That(page.Shown!.Status).IsEqualTo(approves ? ApproverStatus.Approved : ApproverStatus.Rejected);
        await Assert.That(page.Cards.Single().Facts.Select(f => $"{f.Name} {f.Text}")).IsEquivalentTo([now, comes]);
    }

    /// <summary>It ended elsewhere: what runs there is said only from a read of now, and nothing of what one approved elsewhere replaced.</summary>
    [Test]
    [Arguments("rejected")]
    [Arguments("timedOut")]
    [Arguments("approved")]
    public async Task What_ended_elsewhere_says_nothing_from_an_older_read(string status)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        var title = page.Title;
        await Assert.That(page.Cards).IsNotEmpty();
        wire.Rewrite = (path, text) => Approval(path, text, Orders, a => a["status"] = status);
        var held = new TaskCompletionSource<HttpResponseMessage>();
        var arrived = new TaskCompletionSource();
        wire.OnRead = (OfDeployments, () =>
        {
            arrived.TrySetResult();
            return held.Task;
        }
        );
        var reading = page.RefreshAsync();
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await SaysNothingAsync();
        held.SetResult(Wire.Answered(500));
        await reading;
        await SaysNothingAsync();
        wire.OnRead = null;
        await page.RefreshAsync();
        if (status == "approved")
        {
            await SaysNothingAsync();
        }
        else
        {
            await Assert.That(page.Cards.Single().Facts.Select(f => $"{f.Name} {f.Text}")).IsEquivalentTo(["Runs now v2.7.1", "Does not come v2.8.0"]);
        }

        async Task SaysNothingAsync()
        {
            await Assert.That((page.Cards.Count, page.ShowsNews, page.Title)).IsEqualTo((0, false, title));
            await Assert.That(page.Shown!.Targets.All(t => t is { Now: null, LastKnown: null })).IsTrue();
        }
    }

    /// <summary>Where a stage was run again, every line says since when it is not known what runs there.</summary>
    [Test]
    public async Task What_runs_where_a_stage_was_run_again_is_said_not_to_be_known()
    {
        using var phone = await OpenAsync(OlderOnProd(), Others);
        var read = Page(phone, Others).Shown!;
        var approval = read with
        {
            Targets = [read.Targets.First(t => t.Environment == "Prod") with { Environment = "Test", Now = null, LastKnown = new ApprovalVersion("v2.7.0", true), NotKnownSince = "since v2.8.0 was run again", Change = ApprovalChange.Unknown }],
        };

        await Assert.That(ApprovalWords.Replaces(approval).Single()).StartsWith("What Test runs now is not known since v2.8.0 was run again. ");
        await Assert.That(ApprovalWords.Cards(approval).Single().Facts[0].Text).IsEqualTo("not known since v2.8.0 was run again, last v2.7.0");
        await Assert.That(ApprovalWords.Warnings(approval, "Prod", phone.App.Session!.Team!.Connection.Profile).Select(w => w.Text))
            .Contains(t => t.Contains("runs now, not known since v2.8.0 was run again: it may be older.", StringComparison.Ordinal));
    }

    /// <summary>A later run that is deployed is left out only when the older warning is about the very same: else both are there, the later run first.</summary>
    [Test]
    [Arguments("orders-api · Prod runs v2.8.0 (deployed 13 Dec 10:00, run 9119). Approving deploys v2.7.1 over it.", false)]
    [Arguments("orders-api · Demo runs v2.8.0 (deployed 13 Dec 10:00, run 9119). Approving deploys v2.7.1 over it.", true)]
    [Arguments("orders-api · Prod runs v2.9.0 (deployed 13 Dec 10:00, run 9140). Approving deploys v2.7.1 over it.", true)]
    [Arguments("orders-api · Prod runs v2.8.0 (deployed 13 Dec 10:00, run 9119). Approving deploys v2.7.1 over it.\nweb · Prod runs v2.8.0 (deployed 13 Dec 10:00, run 9119). Approving deploys v2.7.1 over it.", true)]
    [Arguments(null, true)]
    public async Task A_later_run_on_another_target_is_said_beside_the_older_version(string? warning, bool isSaid)
    {
        using var phone = await OpenAsync(OlderOnProd(), Others);
        var approval = Page(phone, Others).Shown!;
        await Assert.That(approval.Targets.Select(t => (t.App, t.Environment, t.Change, t.Now?.Label))).Contains(("orders-api", "Prod", ApprovalChange.Older, "v2.8.0"));
        var warnings = ApprovalWords.Warnings(
            approval with { Newer = new NewerRunSnapshot(9119, "orders-api Deploy 20261213.1", NewerRunProgress.Deployed, null, warning, IsByVersion: true) }, "Prod", phone.App.Session!.Team!.Connection.Profile);
        await Assert.That(warnings.Any(w => w.Run == 9119)).IsEqualTo(isSaid);
        await Assert.That(warnings.Select(w => w.Title)).Contains("This is an older version.");
        await Assert.That(warnings[0].Title).IsEqualTo(isSaid ? "There is a newer version." : "This is an older version.");
    }

    /// <summary>All of the deployments' requests are not sent again at every return: a wait and a refusal are respected, and a pull is the person's own.</summary>
    [Test]
    [Arguments(429)]
    [Arguments(403)]
    public async Task Coming_back_does_not_ask_again_what_was_refused(int status)
    {
        var wire = new Wire { OnRead = (OfDeployments, () => Task.FromResult(Wire.Answered(status))) };
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        await Assert.That(page.Shown!.TargetsNotRead).IsTrue();
        wire.Clear();
        await page.OpenAsync();
        await page.OpenAsync();
        await Assert.That(wire.Read).IsEmpty();

        // The approval is due, and what was refused is still not.
        page.Read.Outdate(null);
        await page.OpenAsync();
        await Assert.That(wire.Read.Any(r => r.Contains(ById + Id(Orders), StringComparison.Ordinal))).IsTrue();
        await Assert.That(wire.Read.Any(r => r.Contains(OfDeployments, StringComparison.Ordinal))).IsFalse();
        wire.OnRead = null;
        await page.RefreshAsync();
        await Assert.That(Answers(phone).Check(page).CanRun).IsTrue();
    }

    /// <summary>A read of the deployments that was under way before the approval's, and ends after it, may be from before.</summary>
    [Test]
    public async Task Deployments_that_were_being_read_before_are_read_again()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Orders);
        var page = Page(phone, Orders);
        var held = new TaskCompletionSource();
        wire.Clear();
        wire.OnRead = (OfDeployments, EmptyAsync);
        var before = phone.App.Session!.Team!.Deployments!.RefreshAsync();
        var isRead = new TaskCompletionSource();
        page.Read.Changed += () =>
        {
            if (!page.Read.IsReading)
            {
                isRead.TrySetResult();
            }
        };
        var reading = page.RefreshAsync();
        await isRead.Task.WaitAsync(TimeSpan.FromSeconds(30));
        wire.OnRead = null;
        held.SetResult();
        await before;
        await reading;
        await Assert.That(wire.Read.Count(r => r.Contains(OfDeployments, StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(Answers(phone).Check(page).CanRun).IsTrue();

        async Task<HttpResponseMessage> EmptyAsync()
        {
            await held.Task;
            return Json("""{"count":0,"value":[]}""");
        }
    }

    /// <summary>Whoever answers it, a run that came after it is said.</summary>
    [Test]
    public async Task One_for_others_says_that_a_later_run_is_there()
    {
        var wire = new Wire
        {
            Rewrite = static (path, text) => Approval(path, text, Web, static a =>
                (a["permissions"], a["steps"]![0]!["permissions"]) = ("view", "view")),
        };
        using var phone = await OpenAsync(wire, Web);
        var page = Page(phone, Web);
        await Assert.That(page.HasButtons).IsFalse();
        await Assert.That(page.Warnings.Select(w => (w.Title, w.Run))).IsEquivalentTo([("There is a later run.", (int?)9132)]);
    }

    /// <summary>Work items that may not be read: the commits are there, and that the items are left out.</summary>
    [Test]
    [Arguments(403)]
    [Arguments(401)]
    public async Task Refused_work_items_leave_the_commits(int status)
    {
        using var phone = await OpenAsync(new Wire { OnRead = ("_apis/wit/artifactUriQuery", () => Task.FromResult(Wire.Answered(status))) }, Orders);
        var news = Page(phone, Orders).News;
        await Assert.That(news.Trouble).IsNull();
        var contents = news.Value!.Single();
        await Assert.That((contents.Commits > 0, contents.Items.Count)).IsEqualTo((true, 0));
        await Assert.That(contents.Problem).IsEqualTo("The work items are left out: Azure DevOps refused to show them.");
    }
}
