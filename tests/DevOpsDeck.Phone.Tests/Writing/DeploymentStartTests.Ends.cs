using System.Text.Json.Nodes;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>How a deployment ends, the switch, and what is offered.</summary>
public sealed partial class DeploymentStartTests
{
    /// <summary>Azure DevOps said no: nothing is started, it says so in plain words, and it can be tried again, from the check on.</summary>
    [Test]
    [Arguments(400, "a server's own words")]
    [Arguments(203, "")]
    [Arguments(401, "")]
    [Arguments(403, "Build: Read & execute")]
    [Arguments(404, "")]
    [Arguments(409, "")]
    [Arguments(429, "")]
    public async Task A_refusal_starts_nothing(int status, string says)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
        var page = Page(phone, DeployKind.Deploy, OnProd);
        await Assert.That(page.Problem!).Contains("othing was started").And.Contains(says);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployScreen(DeployKind.Deploy, OnProd));
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
        await Assert.That(Starts(phone).IsUnsure(51)).IsFalse();
    }

    /// <summary>No answer, or one that names no run: it may have been started. Nothing more goes through that pipeline until the runs were read after it.</summary>
    [Test]
    [Arguments("500")]
    [Arguments("503")]
    [Arguments("broken")]
    [Arguments("no run")]
    public async Task Without_an_answer_it_is_not_known_and_never_sent_again(string how)
    {
        var wire = new Wire
        {
            Answer = _ => how == "broken" ? throw new HttpRequestException(HttpRequestError.ResponseEnded, "invented") : how == "no run" ? Json("{}") : Wire.Answered(int.Parse(how, null)),
        };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        await Assert.That(phone.App.TakeWords()).StartsWith("It is not known whether the run was started (orders-api v2.8.0 to Prod and Demo)");
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(Starts(phone).IsUnsure(51)).IsTrue();

        // The same choice, and every other through this pipeline; another pipeline is not concerned.
        var page = Page(phone, DeployKind.Deploy, OnProd);
        await Assert.That(page.WhyNot).IsNotNull();
        await page.CheckAsync();
        await Assert.That(Starts(phone).Asking).IsNull();
        await Assert.That(wire.Checked).HasSingleItem();
        await Assert.That(Starts(phone).WhyNot(51)!).Contains("until the deployments were read again");
        await Assert.That(Starts(phone).WhyNot(53)).IsNull();

        // A read that fails says nothing about it; one that was read whole does.
        wire.OnRead = ("tagFilters=Prod", () => Task.FromResult(Wire.Answered(500)));
        await page.RefreshAsync();
        await Assert.That(Starts(phone).IsUnsure(51)).IsTrue();
        wire.OnRead = null;
        await page.RefreshAsync();
        await Assert.That(Starts(phone).IsUnsure(51)).IsFalse();
        await Assert.That(page.WhyNot).IsNull();
        await Assert.That(page.MayTurnUp!).Contains("It may still turn up");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>What may still turn up is said on the choice and on the question, whatever is chosen, turned or left, for as long as it may.</summary>
    [Test]
    public async Task What_may_still_turn_up_stays_said()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        var time = new Later();
        using var phone = await OpenAsync(wire, environment: built => built with { Time = time });
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        var page = Page(phone, DeployKind.Deploy, OnProd);
        await page.RefreshAsync();
        await Assert.That(page.MayTurnUp!).StartsWith("It is not known whether orders-api v2.8.0 to Prod and Demo was started at ");
        page.Choose(DeployPick.Version, "v2.7.1");
        page.Turn("deployWeb", isOn: false);
        await Assert.That(page.MayTurnUp).IsNotNull();
        phone.App.Back();
        phone.App.Session!.Keep(phone.App.Navigation.Stack);
        var question = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await Assert.That(question.Warnings[0]).IsEqualTo(Page(phone, DeployKind.Deploy, OnProd).MayTurnUp);
        phone.App.Back();

        // Another one that Azure DevOps refuses, or starts, says nothing about it either.
        wire.Answer = _ => Wire.Answered(403);
        await CheckAndConfirmAsync(phone);
        await Assert.That(Page(phone, DeployKind.Deploy, OnProd).MayTurnUp).IsNotNull();
        wire.Answer = null;
        await CheckAndConfirmAsync(phone);
        await Deployments(phone).RefreshAsync();
        await Assert.That(Starts(phone).MayTurnUp(51)).IsNotNull();

        // Also after a restart: it is still stored.
        var saved = phone.App.Session!.Saved;
        await Assert.That(phone.App.Unsure.DeploymentsOf(saved.Organisation, saved.UserId, saved.ProjectId)).HasSingleItem();

        time.By = TimeSpan.FromMinutes(14);
        await Assert.That(Starts(phone).MayTurnUp(51)).IsNotNull();
        time.By = TimeSpan.FromMinutes(16);
        await Assert.That(Starts(phone).MayTurnUp(51)).IsNull();
        await Deployments(phone).RefreshAsync();
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>It is over with once the run is among the deployments: this person's, through that pipeline, of then, with what was sent.</summary>
    [Test]
    [Arguments("it", true)]
    [Arguments("another person's", false)]
    [Arguments("another version", false)]
    [Arguments("another mode", false)]
    [Arguments("an earlier one", false)]
    public async Task A_run_that_turned_up_ends_it(string which, bool ends)
    {
        var me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire, environment: built => built with { Invented = (built.Invented!.Value.Connection with { UserId = me }, built.Invented.Value.Token) });
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        var now = phone.Invented.Time.GetUtcNow();
        wire.Rewrite = (path, text) => WithRun(path, text, run =>
        {
            (run["id"], run["sourceBranch"], run["queueTime"]) = (9197, which == "another version" ? "refs/tags/v2.7.1" : "refs/tags/v2.8.0", now.AddMinutes(which == "an earlier one" ? -5 : 0).ToString("O"));
            run["templateParameters"]!["environment"] = which == "another mode" ? "Release" : "Hotfix";
            run["requestedFor"]!["id"] = which == "another person's" ? "5a3c1e00-0000-4000-8000-000000000002" : me.ToString("D");
        });
        wire.OnRead = ("/builds/9197/timeline", static async () => Json(await File.ReadAllTextAsync(Path.Combine(InventedPhone.Fixtures("default"), "deployments", "timeline-9129.json"))));
        await Deployments(phone).RefreshAsync();
        await Assert.That(Deployments(phone).Runs.Value!.List.Runs.Select(r => r.Id)).Contains(9197);
        await Assert.That(Starts(phone).IsUnsure(51)).IsFalse();
        await Assert.That(Starts(phone).MayTurnUp(51) is null).IsEqualTo(ends);
    }

    /// <summary>The moment of a read is that of its beginning: one that was under way while it was sent says nothing about it.</summary>
    [Test]
    public async Task A_read_that_was_under_way_does_not_make_it_known()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        var (reached, goOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        wire.Hold = _ =>
        {
            reached.TrySetResult();
            return goOn.Task;
        };
        var read = Deployments(phone).RefreshAsync();
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
        wire.Hold = null;
        await ConfirmAsync(phone);
        await Assert.That((read.IsCompleted, Starts(phone).IsUnsure(51))).IsEqualTo((false, true));
        goOn.SetResult();
        await read;
        await Assert.That(Deployments(phone).Runs.Value!.List.IsPartial).IsFalse();
        await Assert.That(Starts(phone).IsUnsure(51)).IsTrue();
        await Deployments(phone).RefreshAsync();
        await Assert.That(Starts(phone).IsUnsure(51)).IsFalse();
    }

    /// <summary>A read that misses a part does not say that the run is not there.</summary>
    [Test]
    public async Task A_read_in_part_does_not_make_it_known()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        wire.OnRead = ("statusFilter=notStarted", () => Task.FromResult(Wire.Answered(500)));
        await Deployments(phone).RefreshAsync();
        await Assert.That((Deployments(phone).Runs.Trouble, Deployments(phone).Runs.Value!.List.IsPartial)).IsEqualTo((null, true));
        await Assert.That(Starts(phone).IsUnsure(51)).IsTrue();
    }

    /// <summary>The phone stores which pipeline and when, whatever is kept beside it, and no name or version.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_is_stored_of_it_is_a_number_and_a_time(bool remembers)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { RememberLists = remembers });
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        var stored = new UnsureChanges(Path.Combine(phone.Folder, "changes"), phone.Keys, isOn: true);
        await stored.LoadAsync();
        var saved = phone.App.Session!.Saved;
        var (item, state) = stored.DeploymentsOf(saved.Organisation, saved.UserId, saved.ProjectId).Single();
        await Assert.That(item).IsEqualTo(new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, 51, IsDeployment: true));
        await Assert.That(DateTimeOffset.TryParseExact(state.State, "O", null, System.Globalization.DateTimeStyles.None, out _)).IsTrue();

        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Session!.Starts.IsUnsure(51)).IsTrue();
        if (!remembers)
        {
            await Assert.That(next.TakeWords()).StartsWith("It is not known whether the run was started (pipeline 51, ");
        }

        // Turned off, it stays, and what else there was goes.
        next.Unsure.Note(new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, 4101), "Active");
        await Assert.That(next.Unsure.Flush()).IsTrue();
        next.Set(s => s with { RememberLists = false });
        var left = new UnsureChanges(Path.Combine(phone.Folder, "changes"), phone.Keys, isOn: true);
        await left.LoadAsync();
        await Assert.That((left.DeploymentsOf(saved.Organisation, saved.UserId, saved.ProjectId).Count, left.Of(saved.Organisation, saved.UserId, saved.ProjectId).Count)).IsEqualTo((1, 0));
    }

    /// <summary>What the phone cannot store is not sent, whether it keeps the rest or not.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_cannot_be_stored_is_not_sent(bool remembers)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { RememberLists = remembers });
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        phone.Keys.Made = () => throw new IOException("No room, invented.");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Page(phone, DeployKind.Deploy, OnProd).Problem!).Contains("the phone could not store that a run may be started");
        phone.Keys.Made = null;
    }

    private static async Task CheckAndConfirmAsync(InventedApp phone)
    {
        var page = Page(phone, DeployKind.Deploy, OnProd);
        await page.OpenAsync();
        await page.CheckAsync();
        Starts(phone).Asking!.Names.ToList().ForEach(n => n.Typed = n.Name);
        await ConfirmAsync(phone);
    }

    // The run that waits on Prod once more, changed.
    private static string WithRun(string path, string text, Action<JsonNode> change)
    {
        if (!path.Contains("/builds?", StringComparison.Ordinal) || JsonNode.Parse(text) is not { } read || read["value"] is not JsonArray runs
            || runs.FirstOrDefault(r => (int?)r!["id"] == 9119) is not { } run)
        {
            return text;
        }

        var more = run.DeepClone();
        change(more);
        runs.Insert(0, more);
        return read.ToJsonString();
    }

    private sealed class Later : TimeProvider
    {
        private readonly TimeProvider _of = System;

        public TimeSpan By { get; set; }

        public override DateTimeOffset GetUtcNow() => _of.GetUtcNow() + By;
    }

    /// <summary>A read that began before it was sent says nothing about it.</summary>
    [Test]
    public async Task A_read_from_before_it_does_not_make_it_known()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        Starts(phone).Seen(Starts(phone).Moment, []);
        var before = Starts(phone).Moment;
        await ConfirmAsync(phone);
        Starts(phone).Seen(before, []);
        await Assert.That(Starts(phone).IsUnsure(51)).IsTrue();
        Starts(phone).Seen(Starts(phone).Moment, []);
        await Assert.That(Starts(phone).IsUnsure(51)).IsFalse();
    }

    /// <summary>Android stopped the app before the answer, or after it: the next start says so, once, and holds the pipeline.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_restart_knows_that_one_may_have_been_started(bool isStoppedOnTheWay)
    {
        var never = new TaskCompletionSource();
        var wire = new Wire { Answer = _ => Wire.Answered(500), Until = isStoppedOnTheWay ? never.Task : Task.CompletedTask };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        var sending = ConfirmAsync(phone);
        if (isStoppedOnTheWay)
        {
            await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        }
        else
        {
            await sending;
        }

        var next = phone.Again();

        // Really stopped: its own last write is not in the way of the next one's.
        await sending;
        await next.StartAsync();
        await Assert.That(next.TakeWords()).StartsWith("It is not known whether the run was started");
        await Assert.That(next.Session!.Starts.IsUnsure(51)).IsTrue();
        await Assert.That(next.Session.Starts.WhyNot(51)!).Contains("It is not known");
        await next.Session.Team!.Deployments!.RefreshAsync();
        await Assert.That(next.Session.Starts.IsUnsure(51)).IsFalse();
        await Assert.That(wire.Written).HasSingleItem();
        never.TrySetCanceled();
    }

    /// <summary>While one is out, what is stored of an earlier one through the same pipeline does not take its place, nor count it as told.</summary>
    [Test]
    [Arguments("read")]
    [Arguments("told")]
    public async Task What_is_out_stays_stored(string what)
    {
        var never = new TaskCompletionSource();
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        await Assert.That(phone.App.TakeWords()).IsNotNull();
        await Deployments(phone).RefreshAsync();
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        wire.Until = never.Task;
        var isOut = new TaskCompletionSource();
        var starts = Starts(phone);
        starts.Changed += () => _ = starts.IsAnyOut && isOut.TrySetResult();
        var sending = ConfirmAsync(phone);
        await isOut.Task.WaitAsync(TimeSpan.FromSeconds(30));
        if (what == "read")
        {
            await Deployments(phone).RefreshAsync();
        }
        else
        {
            Starts(phone).Said(51);
        }

        await Assert.That(sending.IsCompleted).IsFalse();
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        // The file as Android would leave it, when it stops the app now.
        var stored = new UnsureChanges(Path.Combine(phone.Folder, "changes"), phone.Keys, isOn: true);
        await stored.LoadAsync();
        var saved = phone.App.Session!.Saved;
        var (_, state) = stored.DeploymentsOf(saved.Organisation, saved.UserId, saved.ProjectId).Single();
        await Assert.That((state.State.Split(';').Length, state.IsSaid)).IsEqualTo((2, false));

        var next = phone.Again();

        // Really stopped: its own last write is not in the way of the next one's.
        await sending;
        await next.StartAsync();
        await Assert.That(next.TakeWords()!.Split("It is not known whether the run was started").Length - 1).IsEqualTo(2);
        never.TrySetCanceled();
    }

    /// <summary>Off, as it is at first: no button, no request, and the address is refused.</summary>
    [Test]
    public async Task Off_there_is_nothing_of_it()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, isOn: false);
        await Assert.That(phone.App.Settings.Shown!.StartDeployments).IsFalse();
        await Assert.That(Starts(phone).IsOn).IsFalse();
        phone.App.Navigation.Push(new DeployScreen(DeployKind.Deploy, OnProd));
        var page = Page(phone, DeployKind.Deploy, OnProd);
        await page.OpenAsync();
        await Assert.That(page.WhyNot).IsEqualTo("Start deployments is off in Settings.");
        await page.CheckAsync();
        await Assert.That((wire.Checked.Count, wire.Written.Count, Starts(phone).Asking)).IsEqualTo((0, 0, null));
        await phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Writes).IsNotEmpty();
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).DoesNotContain("Start deployments");
        await phone.App.TurnDeploymentsOnAsync(() => Task.FromResult(true));
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).Contains("Start deployments");
    }

    /// <summary>Turning it on asks who it is, every time; turning it off does not.</summary>
    [Test]
    public async Task The_switch_asks_who_it_is()
    {
        using var phone = await OpenAsync(new Wire(), isOn: false);
        await Assert.That(await phone.App.TurnDeploymentsOnAsync(() => Task.FromResult(false))).StartsWith("It is still off");
        await Assert.That(await phone.App.TurnDeploymentsOnAsync(() => throw new InvalidOperationException("invented"))).StartsWith("It is still off");
        phone.HasScreenLock = false;
        await Assert.That(await phone.App.TurnDeploymentsOnAsync(() => throw new InvalidOperationException("not asked"))).StartsWith("This phone has no screen lock");
        await Assert.That(phone.App.Settings.Shown!.StartDeployments).IsFalse();
        phone.HasScreenLock = true;
        await phone.App.TurnDeploymentsOnAsync(() => Task.FromResult(true));
        await Assert.That(Starts(phone).IsOn).IsTrue();

        // It is of the project, and stays after a restart. A phone that lost its screen lock starts nothing.
        await phone.Again().StartAsync();
        await Assert.That(Starts(phone).IsOn).IsTrue();
        phone.HasScreenLock = false;
        await Assert.That(Starts(phone).WhyNot(51)).IsEqualTo(DeploymentStarts.Refusal(InventedApp.NoLock));
        phone.App.TurnDeploymentsOff();
        await Assert.That(Starts(phone).IsOn).IsFalse();
    }

    /// <summary>Each line is there, and one that cannot be done says why. The phone offers versions only.</summary>
    [Test]
    public async Task The_menu_says_why_not()
    {
        using var phone = await OpenAsync(new Wire());
        await Deployments(phone).OpenAsync();
        await Assert.That(Deployments(phone).OptionsOf(OnProd).Select(o => (o.Title, o.WhyNot))).IsEquivalentTo(
            [("Deploy…", null), ("Redeploy…", null), ("Roll back…", (string?)null)]);
        await Assert.That(Deployments(phone).OptionsOf("search-indexer/Test")[0].WhyNot).IsEqualTo(DeployWords.OwnPipeline);
        await Assert.That(Deployments(phone).OptionsOf("web/Prod").Select(o => o.WhyNot is null)).IsEquivalentTo([false, false, true]);
        await Assert.That(Deployments(phone).OptionsOf(OnTest)[2].WhyNot!).Contains("shares its stage deploy_test with orders-api docs · Test");
        await Assert.That(Deployments(phone).OptionsOf(DocsOnTest)[2].WhyNot).IsEqualTo("The profile says rollback: false for orders-api docs · Test.");
        await Assert.That(Deployments(phone).OptionsOf("web/Demo")[2].WhyNot!).StartsWith("No earlier successful deployment");
        await Assert.That(Deployments(phone).CanDeploy).IsTrue();
        phone.App.Navigation.Push(new DeployScreen(DeployKind.Deploy, null));
        var page = phone.App.Session!.Team!.Deploy(new DeployScreen(DeployKind.Deploy, null))!;
        await page.OpenAsync();
        await Assert.That((page.App, page.WhyNot)).IsEqualTo((null, "Choose where."));
        await Assert.That(page.RowsOf(DeployPick.Where).Select(r => r.Key)).IsEquivalentTo([OnTest, OnProd, "orders-api/Demo", DocsOnTest]);
        page.Choose(DeployPick.Where, OnTest);

        // Trial deploys a branch: it is not among them.
        await Assert.That(page.RowsOf(DeployPick.Mode).Select(r => r.Title)).IsEquivalentTo(["Release", "Docs"]);
        await Assert.That(page.RowsOf(DeployPick.Version)[0]).IsEqualTo(new DeployRow("v2.8.0", "v2.8.0", "tagged Mon 14 Dec", null, IsChosen: true));
    }

    /// <summary>Of what the phone kept nothing is deployed: it is read first.</summary>
    [Test]
    public async Task What_was_kept_is_not_deployed_on()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        await (await ChooseAsync(phone, DeployKind.Deploy, OnProd)).RefreshAsync();
        await phone.Again().StartAsync();
        wire.OnRead = ("tagFilters=Prod", () => Task.FromResult(Wire.Answered(500)));
        phone.App.Navigation.Push(new DeployScreen(DeployKind.Deploy, OnProd));
        var page = Page(phone, DeployKind.Deploy, OnProd);
        await Assert.That(page.WhyNot).IsNotNull();
        await page.OpenAsync();
        await Assert.That(page.WhyNot!).Contains("could not be read");
        await page.CheckAsync();
        await Assert.That(wire.Checked).IsEmpty();
    }

    /// <summary>The last look is made of what the desktop's reads; these are its requests.</summary>
    [Test]
    public async Task The_requests_of_a_deployment()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        wire.Clear();
        _ = await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        var opened = wire.Read.Count;
        wire.Clear();
        await Page(phone, DeployKind.Deploy, OnProd).CheckAsync();
        await Assert.That(wire.Read).IsEmpty();
        Starts(phone).Asking!.Names[0].Typed = "Prod";
        await ConfirmAsync(phone);
        await Assert.That((opened, wire.Read.Count, wire.Written.Count)).IsEqualTo((54, 15, 1));
    }

    /// <summary>Disconnecting waits for one that has gone out, and says what became of it, also when nothing was heard.</summary>
    [Test]
    [Arguments(200, "Your last deployment was started.")]
    [Arguments(403, "Your last deployment was not started.")]
    [Arguments(500, PhoneApp.RunNotHeard)]
    public async Task Disconnecting_waits_for_one_on_its_way(int status, string said)
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task, Answer = status == 200 ? null : _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        var sending = ConfirmAsync(phone);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        phone.App.Disconnect();
        await Assert.That((phone.App.IsDisconnecting, phone.App.Session is not null)).IsEqualTo((true, true));
        until.SetResult();
        await sending;
        await Assert.That((phone.App.IsDisconnecting, phone.App.Session, phone.App.Connecting!.Reason)).IsEqualTo((false, null, said));
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The invented organisation breaks the connection of the run and not of its check.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_connection_that_breaks_while_it_is_sent_is_not_known(bool isRollBack)
    {
        using var phone = await OpenAsync(new Wire());
        phone.Invented.Pretends = Pretend.BreaksWhileSending;
        _ = isRollBack ? await BackAsync(phone) : await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        await Assert.That(Starts(phone).IsUnsure(51)).IsTrue();
    }
}
