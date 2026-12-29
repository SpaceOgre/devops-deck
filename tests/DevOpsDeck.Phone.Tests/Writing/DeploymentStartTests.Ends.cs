using DevOpsDeck.Phone.Fixtures;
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
        await Assert.That(page.Problem!).Contains("it may still turn up");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>A read that began before it was sent says nothing about it.</summary>
    [Test]
    public async Task A_read_from_before_it_does_not_make_it_known()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        Starts(phone).Seen(Starts(phone).Moment);
        var before = Starts(phone).Moment;
        await ConfirmAsync(phone);
        Starts(phone).Seen(before);
        await Assert.That(Starts(phone).IsUnsure(51)).IsTrue();
        Starts(phone).Seen(Starts(phone).Moment);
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
        await next.StartAsync();
        await Assert.That(next.TakeWords()).StartsWith("It is not known whether the run was started");
        await Assert.That(next.Session!.Starts.IsUnsure(51)).IsTrue();
        await Assert.That(next.Session.Starts.WhyNot(51)!).Contains("It is not known");
        await next.Session.Team!.Deployments!.RefreshAsync();
        await Assert.That(next.Session.Starts.IsUnsure(51)).IsFalse();
        await Assert.That(wire.Written).HasSingleItem();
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
        await Assert.That(Starts(phone).WhyNot(51)).IsEqualTo(DeploymentStarts.NoScreenLock);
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
            [("Deploy…", null), ("Redeploy…", null), ("Roll back…", (string?)DeployWords.NoRollBack)]);
        await Assert.That(Deployments(phone).OptionsOf("search-indexer/Test")[0].WhyNot).IsEqualTo(DeployWords.OwnPipeline);
        await Assert.That(Deployments(phone).OptionsOf("web/Prod").Select(o => o.WhyNot)).DoesNotContain((string?)null);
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
        await Assert.That((opened, wire.Read.Count, wire.Written.Count)).IsEqualTo((53, 15, 1));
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
    public async Task A_connection_that_breaks_while_it_is_sent_is_not_known()
    {
        using var phone = await OpenAsync(new Wire());
        phone.Invented.Pretends = Pretend.BreaksWhileSending;
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await ConfirmAsync(phone);
        await Assert.That(Starts(phone).IsUnsure(51)).IsTrue();
    }
}
