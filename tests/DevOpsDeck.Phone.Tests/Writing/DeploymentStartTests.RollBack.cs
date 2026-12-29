using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Roll back: a stage of an earlier run once more, asked about and sent as every other deployment, but without a check.</summary>
public sealed partial class DeploymentStartTests
{
    private const string OnDemo = "orders-api/Demo";
    private const string WebOnTest = "web/Test";
    private const string AgainOnce = """{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false}""";

    /// <summary>What is chosen is the run and nothing else; it is asked about at once, sent once, and that run opens.</summary>
    [Test]
    public async Task A_roll_back_is_asked_about_and_sent_once()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Navigation.Push(new DeployScreen(DeployKind.RollBack, OnProd));
        var page = Page(phone, DeployKind.RollBack, OnProd);
        await page.OpenAsync();
        await Assert.That((page.Title, page.App, page.Where!.Name, page.What, page.WhyNot)).IsEqualTo(
            ("Roll back", "orders-api", "Prod", null, "Pick the run to go back to: Roll back has no default."));
        await page.CheckAsync();
        await Assert.That(Starts(phone).Asking).IsNull();
        await Assert.That(page.RowsOf(DeployPick.Run).Select(r => r.Key)).IsEquivalentTo(["9109", "9134", "9080"]);
        page.Choose(DeployPick.Run, "9109");
        await Assert.That((page.What, page.WhyNot, page.Mode, page.Parts.Count, page.Goes.Count)).IsEqualTo(("v2.7.0", null, null, 0, 0));
        await Assert.That(page.WhatNote!).StartsWith("run 9109, deployed ");
        await Assert.That(page.Facts.Select(f => $"{f.Label}: {f.Text}")).IsEquivalentTo(
        [
            "Runs there now: v2.7.1", "Runs again: deploy_prod of run 9109", "Parameters: environment = Release, deployApi = true, deployWeb = true, includeDocs = false",
            "Also takes back: perhaps orders-api on Demo in place of v2.7.0", "Approval: asked in Azure DevOps if needed",
        ]);

        // What is on its way there is said first.
        await Assert.That(page.Warnings[0]).IsEqualTo("orders-api · Prod has v2.7.2 waiting for approval (run 9129) already: the roll back runs as well.");
        await Assert.That(page.Warnings).Contains("Azure DevOps may run the stages after it again: Deploy to Demo (orders-api · Demo). They would go back to that run too.");
        await page.CheckAsync();

        var question = Starts(phone).Asking!;
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployAskScreen(question));
        await Assert.That((question.Title, question.Verb, question.IsChecked, question.IsOfApps, question.PartsText)).IsEqualTo(("Roll back Prod to v2.7.0?", "Roll back", false, false, null));
        await Assert.That(question.Puts.Select(p => $"{p.What} on {p.Environment.Name} for {p.Before} {p.IsSure}")).IsEquivalentTo(["v2.7.0 on Prod for v2.7.1 True", "v2.7.0 on Demo for v2.7.0 False"]);
        await Assert.That(question.Facts.Select(f => f.Label)).IsEquivalentTo(["Runs again", "Parameters"]);
        await Assert.That(question.Warnings).IsEquivalentTo(page.Warnings);
        await Assert.That(question.Production).IsEqualTo("Prod is production. Once it runs, it can only be undone by deploying again.");
        await Assert.That(question.Names.Select(n => n.Name)).IsEquivalentTo(["Prod"]);
        await Starts(phone).ConfirmAsync(question, NotAsked);
        question.Names[0].Typed = "Prod";
        await Assert.That((wire.Written.Count, wire.Checked.Count)).IsEqualTo((0, 0));

        var asked = 0;
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Starts(phone).ConfirmAsync(question, _ => Task.FromResult(++asked == 1))));
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(wire.Written).IsEquivalentTo([$"{Again(9109, "deploy_prod")} {AgainOnce}"]);
        await Assert.That(wire.Checked).IsEmpty();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new RunScreen(9109));
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Started the roll back of orders-api on Prod to v2.7.0.");
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
        await Deployments(phone).OpenAsync();
        await Assert.That(Deployments(phone).Targets.Single(t => t.Key == OnProd).Incoming.Select(i => i.RunId)).Contains(9109);
    }

    /// <summary>Production behind another stage, by an environment nobody marked, or by stages that nobody knows: its name is typed.</summary>
    [Test]
    [Arguments("a later stage", WebOnTest, "Prod", "Prod is production.")]
    [Arguments("none is marked", OnDemo, "Demo", "The team profile does not say whether Demo is production")]
    [Arguments("the stages cannot be read", OnDemo, "Prod", "Prod is production.")]
    [Arguments("a stage the profile does not name", OnDemo, "Demo", "It is not known what the stages after it deploy, so the app treats this as production.")]
    [Arguments("known not to be", OnDemo, "", null)]
    public async Task What_a_roll_back_may_reach_of_production_is_typed(string how, string target, string names, string? says)
    {
        var wire = new Wire
        {
            Rewrite = how == "a stage the profile does not name" ? static (path, text) => Stages(path, text, 9080, stages =>
            {
                var more = stages.Single(s => (string?)s["identifier"] == "deploy_demo").DeepClone();
                (more["id"], more["identifier"], more["name"], more["order"]) = ("5a3c1e00-0000-4000-8000-00d908000099", "deploy_more", "Deploy more", 9);
                return more;
            }) : null,
        };
        using var phone = await OpenAsync(wire, how == "none is marked" ? Without("production") : null);
        phone.App.Navigation.Push(new DeployScreen(DeployKind.RollBack, target));
        var page = Page(phone, DeployKind.RollBack, target);
        await page.OpenAsync();
        if (how == "the stages cannot be read")
        {
            // It changed since they were, so they are asked for again.
            wire.Rewrite = (path, text) => Touched(text, path, 9080, phone.Invented.Time.GetUtcNow());
            wire.OnRead = ("/builds/9080/timeline", () => Task.FromResult(Wire.Answered(500)));
            await page.RefreshAsync();
        }

        page.Choose(DeployPick.Run, target == OnDemo ? "9080" : "9118");
        await page.CheckAsync();
        var question = Starts(phone).Asking!;
        await Assert.That(string.Join(',', question.Names.Select(n => n.Name))).IsEqualTo(names);
        await Assert.That(question.Production?.StartsWith(says ?? "?", StringComparison.Ordinal)).IsEqualTo(says is null ? null : true);
        if (names.Length > 0)
        {
            await Starts(phone).ConfirmAsync(question, NotAsked);
            await Assert.That(wire.Written).IsEmpty();
        }
    }

    /// <summary>Compared as for Deploy, and left as Deploy is.</summary>
    [Test]
    [Arguments("another version runs there", "orders-api · Prod runs v2.6.8")]
    [Arguments("one is not on its way any more", "any more")]
    [Arguments("the runs cannot be read", "could not be compared again")]
    public async Task What_changed_before_a_roll_back_sends_nothing(string what, string says)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        _ = await BackAsync(phone);
        Change(wire, what);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployScreen(DeployKind.RollBack, OnProd));
        await Assert.That(Page(phone, DeployKind.RollBack, OnProd).Problem!).StartsWith("Nothing was ").And.Contains(says);
    }

    [Test]
    [Arguments("left")]
    [Arguments("locked")]
    [Arguments("back")]
    [Arguments("link")]
    [Arguments("profile")]
    [Arguments("switch")]
    [Arguments("name")]
    public async Task A_late_yes_to_a_roll_back_sends_nothing(string how)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { AskFingerprint = how == "locked" });
        var starts = Starts(phone);
        var question = await BackAsync(phone);
        await starts.ConfirmAsync(question, _ =>
        {
            Interrupt(phone, question, how);
            return Task.FromResult(true);
        });
        await Assert.That((wire.Written.Count, starts.IsBusy)).IsEqualTo((0, false));
    }

    /// <summary>In Azure DevOps' words, and the person is where they chose it.</summary>
    [Test]
    [Arguments(0, "Azure DevOps did not take the roll back: Stage deploy_test of build 9105 cannot be retried: the build's retention policy no longer keeps its artifacts. Nothing was started.")]
    [Arguments(404, "Azure DevOps did not take the roll back. Its run may be gone, or runs again already. Nothing was started.")]
    [Arguments(403, WriteScopes.RunRefused)]
    public async Task A_roll_back_that_is_refused_starts_nothing(int status, string says)
    {
        var wire = new Wire { Answer = status == 0 ? null : _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        _ = await BackAsync(phone, WebOnTest, "9105");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployScreen(DeployKind.RollBack, WebOnTest));
        await Assert.That(Page(phone, DeployKind.RollBack, WebOnTest).Problem).IsEqualTo(says);
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>A run that has not finished cannot have a stage run again, so it is not asked about.</summary>
    [Test]
    public async Task A_run_that_has_not_finished_is_not_gone_back_to()
    {
        using var phone = await OpenAsync(new Wire());
        phone.App.Navigation.Push(new DeployScreen(DeployKind.RollBack, WebOnTest));
        var page = Page(phone, DeployKind.RollBack, WebOnTest);
        await page.OpenAsync();
        page.Choose(DeployPick.Run, "9130");
        await Assert.That(page.WhyNot).IsEqualTo("Run 9130 has not finished; a stage of it can be retried once it has.");
        await page.CheckAsync();
        await Assert.That(Starts(phone).Asking).IsNull();
    }

    /// <summary>
    /// No answer: nothing more goes through that pipeline until the deployments were read, and it stays said until that stage has a newer
    /// attempt. A new run, or another stage of it that ran again, is not it.
    /// </summary>
    [Test]
    [Arguments("nothing", false, false)]
    [Arguments("nothing", true, false)]
    [Arguments("a new run", false, false)]
    [Arguments("a new run", true, false)]
    [Arguments("another stage", false, false)]
    [Arguments("an earlier attempt", true, false)]
    [Arguments("it", false, true)]
    [Arguments("it", true, true)]
    public async Task A_roll_back_without_an_answer_is_over_with_a_newer_attempt(string which, bool isAfterRestart, bool ends)
    {
        var me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire, environment: built => built with { Invented = (built.Invented!.Value.Connection with { UserId = me }, built.Invented.Value.Token) });
        _ = await BackAsync(phone);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
        if (!isAfterRestart)
        {
            await Assert.That(phone.App.TakeWords()).IsEqualTo("It is not known whether the roll back of orders-api on Prod to v2.7.0 was started: the app did not hear from Azure DevOps. Look at run 9109.");
        }

        await Assert.That(Starts(phone).WhyNot(51)!).Contains("Look at run 9109. Nothing more can be started through this pipeline");

        // Stored are numbers alone.
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        var saved = phone.App.Session!.Saved;
        var (item, state) = phone.App.Unsure.DeploymentsOf(saved.Organisation, saved.UserId, saved.ProjectId).Single();
        await Assert.That(item).IsEqualTo(new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, 51, IsDeployment: true));
        await Assert.That(state.State).Matches(@"\A[0-9T:.+Z-]+ 9109\z");

        var app = phone.App;
        if (isAfterRestart)
        {
            app = phone.Again();
            await app.StartAsync();
            await Assert.That(app.TakeWords()!).StartsWith("It is not known whether a roll back to run 9109, ").And.EndsWith("Look at run 9109.");
        }

        var starts = app.Session!.Starts;
        await Assert.That(starts.IsUnsure(51)).IsTrue();
        var now = phone.Invented.Time.GetUtcNow();
        wire.Rewrite = which switch
        {
            "nothing" => null,
            "a new run" => (path, text) => WithRun(path, text, run =>
                (run["id"], run["queueTime"], run["requestedFor"]!["id"]) = (9197, now.ToString("O"), me.ToString("D"))),
            _ => (path, text) => Touched(Stages(path, text, 9109, stages =>
            {
                var stage = stages.Single(s => (string?)s["identifier"] == (which == "another stage" ? "deploy_demo" : "deploy_prod"));
                (stage["attempt"], stage["startTime"], stage["finishTime"]) = (2, now.AddMinutes(which == "an earlier attempt" ? -30 : 0).ToString("O"), now.AddMinutes(1).ToString("O"));
                return null;
            }), path, 9109, now),
        };
        wire.OnRead = ("/builds/9197/timeline", static async () => Json(await File.ReadAllTextAsync(Path.Combine(InventedPhone.Fixtures("default"), "deployments", "timeline-9129.json"))));
        var deployments = app.Session.Team!.Deployments!;
        await deployments.RefreshAsync();
        await Assert.That((deployments.Runs.Trouble, starts.IsUnsure(51))).IsEqualTo((null, false));
        if (which is not "nothing" and not "a new run")
        {
            await Assert.That(deployments.Runs.Value!.List.Runs.Single(r => r.Id == 9109).Stages!.Any(s => s.Attempt == 2)).IsTrue();
        }

        await Assert.That(starts.MayTurnUp(51) is null).IsEqualTo(ends);
        if (!ends)
        {
            await Assert.That(starts.MayTurnUp(51)!).Contains(isAfterRestart ? "whether a roll back to run 9109 was started at " : "whether the roll back of orders-api on Prod to v2.7.0 was started at ")
                .And.Contains("look at run 9109 before");
        }
    }

    /// <summary>A permission is for that run and that stage, once.</summary>
    [Test]
    public async Task Another_stage_or_run_than_the_permitted_one_is_not_sent()
    {
        await Assert.That(new RollBackPermission(9109, "deploy_prod", TimeProvider.System).TryUse(9080, "deploy_prod")).IsFalse();
        await Assert.That(new RollBackPermission(9109, "deploy_prod", TimeProvider.System).TryUse(9109, "deploy_demo")).IsFalse();
        var once = new RollBackPermission(9109, "deploy_prod", TimeProvider.System);
        await Assert.That((once.TryUse(9109, "deploy_prod"), once.TryUse(9109, "deploy_prod"))).IsEqualTo((true, false));
    }

    /// <summary>The send step holds the permission itself: with one for another run nothing leaves, and the right one goes once.</summary>
    [Test]
    public async Task The_send_step_sends_only_what_the_permission_is_for()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await BackAsync(phone);
        var plan = (RollBackPlan)question.Plan;
        var send = phone.App.Session!.Send;
        foreach (var other in new[] { new RollBackPermission(9080, "deploy_prod", TimeProvider.System), new RollBackPermission(9109, "deploy_demo", TimeProvider.System) })
        {
            _ = await send.RollBackAsync(other, plan);
        }

        await Assert.That(wire.Written).IsEmpty();
        var right = new RollBackPermission(9109, "deploy_prod", TimeProvider.System);
        _ = await send.RollBackAsync(right, plan);
        _ = await send.RollBackAsync(right, plan);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>What the page would not go on with is not asked about either: a run that has not finished, and a pipeline that is held up.</summary>
    [Test]
    public async Task What_cannot_go_on_is_not_asked_about()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        var starts = Starts(phone);
        var team = phone.App.Session!.Team!;
        var deployments = team.Deployments!;
        await deployments.OpenAsync();
        var web = deployments.Targets.Single(t => t.Key == WebOnTest);
        DeployRunSnapshot? Run(int id) => deployments.Runs.Value!.List.Runs.FirstOrDefault(r => r.Id == id);
        var unfinished = new RollBackPlan(team.Connection, web, deployments.Targets, Run, DeploymentActionRules.RollbackRuns(web).Single(d => d.RunId == 9130));
        List<DeployQuestion> asked = [];
        starts.Asks += (question, _) => asked.Add(question);
        starts.Ask(unfinished, this);
        await Assert.That(asked).IsEmpty();

        var plan = (RollBackPlan)(await BackAsync(phone)).Plan;
        await ConfirmAsync(phone);
        await Assert.That(starts.IsUnsure(51)).IsTrue();
        starts.Ask(plan, this);
        await Assert.That(asked).HasSingleItem();
    }

    /// <summary>A roll back asks for no version and no tag beside what Deploy's last look reads, and sends one.</summary>
    [Test]
    public async Task The_requests_of_a_roll_back()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        wire.Clear();
        phone.App.Navigation.Push(new DeployScreen(DeployKind.RollBack, OnProd));
        var page = Page(phone, DeployKind.RollBack, OnProd);
        await page.OpenAsync();
        var opened = wire.Read.Count;
        wire.Clear();
        page.Choose(DeployPick.Run, "9109");
        await page.CheckAsync();
        await Assert.That((wire.Read.Count, wire.Checked.Count)).IsEqualTo((0, 0));
        Starts(phone).Asking!.Names[0].Typed = "Prod";
        await ConfirmAsync(phone);
        await Assert.That((opened, wire.Read.Count, wire.Written.Count)).IsEqualTo((32, 14, 1));
    }

    private static string Again(int run, string stage) => $"PATCH /fabrikam-sample/Sample%20Project/_apis/build/builds/{run}/stages/{stage}?api-version=7.1";

    // Up to the question, with each name typed.
    private static async Task<DeployQuestion> BackAsync(InventedApp phone, string target = OnProd, string run = "9109")
    {
        phone.App.Navigation.Push(new DeployScreen(DeployKind.RollBack, target));
        var page = Page(phone, DeployKind.RollBack, target);
        await page.OpenAsync();
        page.Choose(DeployPick.Run, run);
        await page.CheckAsync();
        var question = Starts(phone).Asking ?? throw new InvalidOperationException($"Not asked: {page.WhyNot}");
        question.Names.ToList().ForEach(n => n.Typed = n.Name);
        return question;
    }

    // A run's stages changed, and one more when there is one.
    private static string Stages(string path, string text, int run, Func<IReadOnlyList<JsonNode>, JsonNode?> change)
    {
        if (!path.Contains($"/builds/{run}/timeline", StringComparison.Ordinal))
        {
            return text;
        }

        var read = JsonNode.Parse(text)!;
        var records = read["records"]!.AsArray();
        if (change([.. records.OfType<JsonNode>().Where(r => (string?)r["type"] == "Stage")]) is { } more)
        {
            records.Add(more);
        }

        return read.ToJsonString();
    }

    // A run changed just now, so its stages are read again.
    private static string Touched(string text, string path, int run, DateTimeOffset at)
    {
        if (!path.Contains("/builds?", StringComparison.Ordinal) || JsonNode.Parse(text) is not { } read || read["value"] is not JsonArray runs)
        {
            return text;
        }

        runs.Where(r => (int?)r!["id"] == run).ToList().ForEach(r => r!["lastChangedDate"] = at.ToString("O"));
        return read.ToJsonString();
    }
}
