using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Starting a deployment, over the whole app without its screens; Android's question is the test's.</summary>
public sealed partial class DeploymentStartTests
{
    private const string OnProd = "orders-api/Prod";
    private const string OnTest = "orders-api/Test";
    private const string DocsOnTest = "orders-api docs/Test";

    // Azure DevOps answers the run with 9150 and 9151 in the invented organisation.
    private const int Deployed = 9150;
    private const int Redeployed = 9151;

    private const string HotfixBody =
        """{"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":{"environment":"Hotfix","deployApi":"true","deployWeb":"true","includeDocs":"false"}}""";

    private const string AgainBody =
        """{"resources":{"repositories":{"self":{"refName":"refs/heads/main"}}},"templateParameters":{"environment":"Prod","redeployOf":"9119","deployApi":"true","deployWeb":"false"}}""";

    private static readonly string _profile = File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"));

    /// <summary>Checked once, sent once, byte for byte as it was checked, and the run opens and shows on its row.</summary>
    [Test]
    public async Task A_version_is_checked_asked_about_and_started_once()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await Assert.That((page.Title, page.App, page.Where!.Name, page.Mode, page.What, page.WhatNote, page.WhyNot)).IsEqualTo(
            ("Deploy", "orders-api", "Prod", "Hotfix", "v2.8.0", "tagged Mon 14 Dec", null));
        await Assert.That(page.Facts.Select(f => $"{f.Label}: {f.Text}")).IsEquivalentTo(
        [
            "Runs there now: v2.7.1", "New in it: 7 work items, 10 commits", "Also deploys: orders-api on Demo in place of v2.7.0", "Parameters: environment = Hotfix",
            "Approval: asked in Azure DevOps if needed",
        ]);
        await Assert.That(page.Goes.Select(g => (g.Environment.Name, g.Mark))).IsEquivalentTo([("Prod", "production"), ("Demo", (string?)null)]);
        await page.CheckAsync();
        await Assert.That(wire.Checked).IsEquivalentTo([$"{Post(51)} {{\"previewRun\":true,{HotfixBody[1..]}"]);
        await Assert.That(wire.Written).IsEmpty();

        var question = Starts(phone).Asking!;
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployAskScreen(question));
        await Assert.That((question.Title, question.App, question.IsOfApps, question.PartsText)).IsEqualTo(
            ("Deploy v2.8.0 to Prod and Demo?", "orders-api", false, "Deploys API and Web. Leaves out Docs site."));
        await Assert.That(question.Facts.Select(f => $"{f.Label}: {f.Text}")).IsEquivalentTo(["Mode: Hotfix", "Parameters: environment = Hotfix"]);
        await Assert.That(question.Puts.Select(p => $"{p.What} on {p.Environment.Name} for {p.Before}")).IsEquivalentTo(["v2.8.0 on Prod for v2.7.1", "v2.8.0 on Demo for v2.7.0"]);
        await Assert.That(question.Production).IsEqualTo("Prod is production. Once it runs, it can only be undone by rolling back.");
        await Assert.That(question.Warnings).IsEquivalentTo(page.Warnings);
        await Assert.That(question.Names.Single().Name).IsEqualTo("Prod");
        await Assert.That((question.PromptTitle, question.PromptText)).IsEqualTo(("Deploy v2.8.0 to Prod and Demo", "orders-api"));

        var asked = 0;
        question.Names[0].Typed = "Prod";
        await Starts(phone).ConfirmAsync(question, q =>
        {
            asked++;
            return Task.FromResult(q == question);
        });
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(wire.Written).IsEquivalentTo([$"{Post(51)} {HotfixBody}"]);
        await Assert.That(wire.Checked).HasSingleItem();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new RunScreen(Deployed));
        await Assert.That(phone.App.Navigation.Stack.Any(s => s is DeployScreen or DeployAskScreen)).IsFalse();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Started orders-api v2.8.0 to Prod and Demo.");
        await Assert.That((Starts(phone).Asking, Starts(phone).IsBusy)).IsEqualTo((null, false));

        // The row shows it, and nothing is kept that says it may have been started.
        await Deployments(phone).OpenAsync();
        await Assert.That(Deployments(phone).Targets.Single(t => t.Key == OnProd).Incoming.Select(i => i.RunId)).Contains(Deployed);
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();

        // It is read by its number until the lists have it, its own page opens, and another can be chosen.
        await Deployments(phone).RefreshAsync();
        await Assert.That((Deployments(phone).Runs.Trouble, Deployments(phone).Runs.Value!.List.IsPartial)).IsEqualTo((null, false));
        await Assert.That(Deployments(phone).Targets.Single(t => t.Key == OnProd).Incoming.Select(i => i.RunId)).Contains(Deployed);
        var run = phone.App.Session!.Run(Deployed);
        await run.OpenAsync();
        await Assert.That((run.Run.Trouble, run.Stages.Trouble)).IsEqualTo((null, null));
        await Assert.That((await ChooseAsync(phone, DeployKind.Redeploy, OnProd)).WhyNot).IsNull();
    }

    /// <summary>Away from production there is nothing to type, and Android asks all the same.</summary>
    [Test]
    public async Task Test_needs_no_name_and_asks_who_it_is()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone, DeployKind.Deploy, DocsOnTest, "Docs");
        await Assert.That((question.Names.Count, question.Production, question.IsReady)).IsEqualTo((0, null, true));
        var asked = 0;
        await Starts(phone).ConfirmAsync(question, _ => Task.FromResult(++asked == 0));
        await Assert.That((asked, wire.Written.Count)).IsEqualTo((1, 0));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written.Single()).Contains("\"environment\":\"Docs\"");
    }

    [Test]
    public async Task A_run_is_deployed_again_through_the_redeploy_pipeline()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone, DeployKind.Redeploy, OnProd);
        await Assert.That((question.Title, question.Names.Single().Name, question.PartsText)).IsEqualTo(("Redeploy v2.7.1 to Prod?", "Prod", "Deploys API. Leaves out Web."));
        await Assert.That(question.Facts.Single().Label).IsEqualTo("Run it repeats");
        await Assert.That(question.Facts.Single().Text).StartsWith("9119, deployed ");
        await Assert.That(Page(phone, DeployKind.Redeploy, OnProd).Goes).IsEmpty();
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([$"{Post(53)} {AgainBody}"]);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new RunScreen(Redeployed));
    }

    /// <summary>One run, more than one app and environment: all of it is said, and what of it is production is typed.</summary>
    [Test]
    public async Task Everything_else_it_deploys_is_said()
    {
        using var phone = await OpenAsync(new Wire());
        var page = await ChooseAsync(phone, DeployKind.Deploy, OnTest, "Release");
        page.Turn("includeDocs", isOn: true);
        await Assert.That(page.Facts.Single(f => f.Label == "Also deploys").Text).IsEqualTo(
            "orders-api on Prod in place of v2.7.1, orders-api on Demo in place of v2.7.0 and orders-api docs on Test in place of v2.7.1 (Docs site only)");
        await Assert.That(page.Goes.Select(g => (g.Environment.Name, g.Mark))).IsEquivalentTo([("Test", (string?)null), ("Prod", "production"), ("Demo", null)]);
        page.Choose(DeployPick.Version, "v2.7.0");
        await Assert.That(page.Warnings).Contains("v2.7.0 is older than what orders-api docs on Test runs now (v2.7.1): this takes orders-api docs on Test back.");
        page.Choose(DeployPick.Version, "v2.8.0");
        await page.CheckAsync();
        var question = Starts(phone).Asking!;
        await Assert.That(question.Puts.Select(p => $"{p.App} {p.What} on {p.Environment.Name} for {p.Before}")).IsEquivalentTo(
            ["orders-api v2.8.0 on Test for v2.7.1", "orders-api v2.8.0 on Prod for v2.7.1", "orders-api v2.8.0 on Demo for v2.7.0", "orders-api docs v2.8.0 on Test for v2.7.1 (Docs site only)"]);
        await Assert.That((question.IsOfApps, question.PartsText)).IsEqualTo((true, "Deploys API, Web and Docs site."));
        await Assert.That(question.Names.Select(n => n.Name)).IsEquivalentTo(["Prod"]);
    }

    /// <summary>Only another app's target is production: its name is typed as well, and it is warned of.</summary>
    [Test]
    public async Task Another_apps_production_is_typed_too()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, With(profile =>
        {
            profile["environments"]!.AsArray().Single(e => (string?)e!["name"] == "Test")!["production"] = true;
            var targets = profile["deployments"]!["targets"]!.AsArray();
            targets.Remove(targets.First());
            var docs = targets.Single(t => (string?)t!["app"] == "orders-api docs")!;
            (docs["runs"], docs["pipelines"]) = (15, new JsonArray(51, 53));
        }));

        // The mode goes to Test, where the app itself has no target any more.
        var page = await ChooseAsync(phone, DeployKind.Deploy, DocsOnTest, "Docs");
        await page.CheckAsync();
        var question = Starts(phone).Asking!;
        await Assert.That(question.Names.Select(n => n.Name)).IsEquivalentTo(["Test"]);
        await Assert.That(question.Production).IsEqualTo("Test is production. Once it runs, it can only be undone by rolling back.");
        await Starts(phone).ConfirmAsync(question, NotAsked);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>What another app runs changed, and nothing else did.</summary>
    [Test]
    public async Task A_change_of_another_app_alone_sends_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await ChooseAsync(phone, DeployKind.Deploy, OnTest, "Release");
        page.Turn("includeDocs", isOn: true);
        await page.CheckAsync();
        var question = Starts(phone).Asking!;
        question.Names.ToList().ForEach(n => n.Typed = n.Name);
        wire.Rewrite = static (path, text) => WithNewerRun(path, text, 9126, "refs/tags/v2.6.8");
        wire.OnRead = ("/builds/9199/timeline", static async () => Json(await File.ReadAllTextAsync(Path.Combine(InventedPhone.Fixtures("default"), "deployments", "timeline-9126.json"))));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Problem).IsEqualTo("Nothing was sent: orders-api docs · Test runs v2.6.8 (run 9199) now, not v2.7.1 (run 9126). Start it again to check it against that.");
    }

    /// <summary>What is wrong with a name is said once its box was left, and not while it is written.</summary>
    [Test]
    public async Task A_name_that_does_not_match_says_so()
    {
        var name = new DeployName("Prod") { Typed = "prod" };
        await Assert.That(name.Problem).IsNull();
        name.Leave();
        await Assert.That(name.Problem).IsEqualTo("Write it exactly as Prod, capitals too.");
        name.Typed = "Pro";
        await Assert.That(name.Problem).IsNull();
        name.Typed = "Prod";
        name.Leave();
        await Assert.That(name.Problem).IsNull();
        name.Typed = "";
        name.Leave();
        await Assert.That(name.Problem).IsNull();
    }

    /// <summary>A profile that marks none as production: each counts as that, and each name is typed, by itself.</summary>
    [Test]
    public async Task What_is_not_known_to_be_production_counts_as_it()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Without("production"));
        var question = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await Assert.That(question.Names.Select(n => n.Name)).IsEquivalentTo(["Prod", "Demo"]);
        await Assert.That(question.Production).StartsWith("The team profile does not say whether Prod and Demo are production");
        foreach (var (first, second) in new[] { ("Prod", ""), ("", "Demo"), ("Demo", "Prod"), ("Prod", "Prod") })
        {
            (question.Names[0].Typed, question.Names[1].Typed) = (first, second);
            await Starts(phone).ConfirmAsync(question, NotAsked);
        }

        await Assert.That(wire.Written).IsEmpty();
        (question.Names[0].Typed, question.Names[1].Typed) = ("Prod", "Demo");
        await Starts(phone).ConfirmAsync(question, Yes);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The name exactly, case and all: no prompt comes before.</summary>
    [Test]
    [Arguments("")]
    [Arguments("prod")]
    [Arguments("PROD")]
    [Arguments("Pro")]
    [Arguments("Prod.")]
    [Arguments("Prod Demo")]
    [Arguments("Demo")]
    public async Task Another_name_asks_nothing(string typed)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        question.Names[0].Typed = typed;
        await Assert.That(question.IsReady).IsFalse();
        await Starts(phone).ConfirmAsync(question, NotAsked);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Between the question and the send: what was shown does not hold any more, or cannot be read. Nothing goes, and it says why.</summary>
    [Test]
    [Arguments("another version runs there", "orders-api · Prod runs v2.6.8")]
    [Arguments("one is on its way since", "since. Start it again")]
    [Arguments("one is not on its way any more", "any more")]
    [Arguments("another tag's commit", "v2.8.0")]
    [Arguments("the tag is gone", "v2.8.0")]
    [Arguments("the tag cannot be read", "v2.8.0")]
    [Arguments("the runs cannot be read", "could not be compared again")]
    [Arguments("the unfinished runs cannot be read", "could not be compared again")]
    [Arguments("a run's stages cannot be read", "")]
    public async Task What_changed_since_it_was_shown_sends_nothing(string what, string says)
    {
        var wire = new Wire { Rewrite = what == "one is on its way since" ? (path, text) => WithoutRun(path, text, 9129) : null };
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        Change(wire, what);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();

        // Back at the choice, with the reason.
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployScreen(DeployKind.Deploy, OnProd));
        await Assert.That(Page(phone, DeployKind.Deploy, OnProd).Problem).StartsWith("Nothing was ").And.Contains(says);
        await Assert.That((Starts(phone).Asking, Starts(phone).IsBusy, question.IsReady)).IsEqualTo((null, false, true));
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();

        // The question that was answered cannot be used again.
        await Starts(phone).ConfirmAsync(question, NotAsked);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>The same for a run that is deployed again, which has no tag to look at.</summary>
    [Test]
    [Arguments("another version runs there")]
    [Arguments("the runs cannot be read")]
    public async Task What_changed_before_a_redeploy_sends_nothing(string what)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Redeploy, OnProd);
        Change(wire, what);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Page(phone, DeployKind.Redeploy, OnProd).Problem).StartsWith("Nothing was ");
    }

    /// <summary>A yes that comes after the app was left, locked, sent elsewhere or turned off is nobody's.</summary>
    [Test]
    [Arguments("left")]
    [Arguments("locked")]
    [Arguments("back")]
    [Arguments("link")]
    [Arguments("disconnected")]
    [Arguments("profile")]
    [Arguments("no profile")]
    [Arguments("switch")]
    [Arguments("name")]
    public async Task A_late_yes_sends_nothing(string how)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { AskFingerprint = how == "locked" });
        var starts = Starts(phone);
        var question = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await starts.ConfirmAsync(question, _ =>
        {
            Interrupt(phone, question, how);
            return Task.FromResult(true);
        });
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(starts.IsBusy).IsFalse();
    }

    /// <summary>The same while it is looked at once more, which can take half a minute.</summary>
    [Test]
    [Arguments("left")]
    [Arguments("locked")]
    [Arguments("back")]
    [Arguments("link")]
    [Arguments("profile")]
    [Arguments("no profile")]
    [Arguments("switch")]
    public async Task Leaving_during_the_last_look_sends_nothing(string how)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { AskFingerprint = how == "locked" });
        var starts = Starts(phone);
        var question = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        var (reached, goOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        wire.Hold = path =>
        {
            reached.TrySetResult();
            return goOn.Task;
        };
        var sent = starts.ConfirmAsync(question, Yes);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That((starts.IsSending(question), starts.IsOut(question))).IsEqualTo((true, false));
        Interrupt(phone, question, how);
        goOn.SetResult();
        await sent;
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(starts.IsBusy).IsFalse();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
        if (how == "back")
        {
            await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployScreen(DeployKind.Deploy, OnProd));
            await Assert.That(Page(phone, DeployKind.Deploy, OnProd).Problem).IsEqualTo(DeploymentStarts.ClosedWords);
            await Assert.That(Page(phone, DeployKind.Deploy, OnProd).WhyNot).IsNull();
        }
        else if (how == "link")
        {
            await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4101));
            await Assert.That(phone.App.TakeWords()).IsEqualTo($"orders-api v2.8.0 to Prod and Demo: {DeploymentStarts.ClosedWords}");
        }
    }

    /// <summary>Once it has gone out nothing takes it back, and closing the screen does not say so either.</summary>
    [Test]
    [Arguments("back")]
    [Arguments("link")]
    public async Task Leaving_after_it_went_out_stops_nothing(string how)
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var phone = await OpenAsync(wire);
        var starts = Starts(phone);
        var question = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        var sent = ConfirmAsync(phone);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That((starts.IsSending(question), starts.IsOut(question))).IsEqualTo((true, true));
        Interrupt(phone, question, how);
        await Assert.That(starts.WhyNot(51)).IsEqualTo("orders-api v2.8.0 to Prod and Demo is being started. Closing the screen did not stop it.");
        until.SetResult();
        await sent;
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Started orders-api v2.8.0 to Prod and Demo.");
    }

    /// <summary>Another profile while something is chosen, or asked: its screens close, with a word.</summary>
    [Test]
    [Arguments("profile", false)]
    [Arguments("profile", true)]
    [Arguments("no profile", false)]
    public async Task Another_profile_closes_what_was_being_chosen(string how, bool isAsked)
    {
        using var phone = await OpenAsync(new Wire());
        var page = await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        if (isAsked)
        {
            await page.CheckAsync();
        }

        Interrupt(phone, null, how);
        await Assert.That(phone.App.Navigation.Stack.Any(s => s is DeployScreen or DeployAskScreen)).IsFalse();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("The team profile was replaced, so the deployment you were choosing was closed.");
        await Assert.That(Starts(phone).Asking).IsNull();
        if (how == "profile")
        {
            await Assert.That((await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hurry")).WhyNot).IsNull();
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_question_of_the_phone_that_fails_sends_nothing(bool throws)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await Starts(phone).ConfirmAsync(question, _ => throws ? throw new InvalidOperationException("invented") : Task.FromResult(false));
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployAskScreen(question));
        await Assert.That((question.Problem, question.Names[0].Typed)).IsEqualTo(("Nothing was started: the phone did not say who you are.", "Prod"));

        // The next try asks again.
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>Every tap twice: on Check it, on the button, and after the run was started.</summary>
    [Test]
    public async Task A_double_tap_starts_one_run()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await Task.WhenAll(page.CheckAsync(), page.CheckAsync());
        await page.CheckAsync();
        await Assert.That(wire.Checked).HasSingleItem();
        await Assert.That(phone.App.Navigation.Stack.Count(s => s is DeployAskScreen)).IsEqualTo(1);
        var question = Starts(phone).Asking!;
        question.Names[0].Typed = "Prod";
        var known = new TaskCompletionSource<bool>();
        var asked = 0;
        var first = Starts(phone).ConfirmAsync(question, Prompt);
        await Assert.That(Starts(phone).ConfirmAsync(question, Prompt).IsCompleted).IsTrue();
        known.SetResult(true);
        await Starts(phone).ConfirmAsync(question, Prompt);
        await first;
        await Starts(phone).ConfirmAsync(question, Prompt);
        await Assert.That((asked, wire.Written.Count)).IsEqualTo((1, 1));

        Task<bool> Prompt(DeployQuestion q)
        {
            asked++;
            return known.Task;
        }
    }

    /// <summary>Opening, choosing, coming back, reading again and a restart start nothing, and a question does not come back.</summary>
    [Test]
    public async Task Nothing_but_the_taps_sends()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await Assert.That(wire.Checked).HasSingleItem();
        phone.App.Left();
        phone.App.Returned();
        await Deployments(phone).RefreshAsync();
        var saved = phone.App.Navigation.Save();
        await Assert.That(saved).DoesNotContain("v2.8.0");
        var next = phone.Again();
        await next.StartAsync();
        next.Navigation.Restore(saved);
        await Assert.That(next.Navigation.Stack.Any(s => s is DeployScreen or DeployAskScreen)).IsFalse();
        await Assert.That(next.Session!.Starts.Asking).IsNull();
        await Assert.That((wire.Checked.Count, wire.Written.Count)).IsEqualTo((1, 0));
    }

    /// <summary>The check is refused, or fails: nothing is asked and nothing goes.</summary>
    [Test]
    [Arguments(400, "a server's own words")]
    [Arguments(401, "")]
    [Arguments(403, "Build: Read & execute")]
    [Arguments(404, "")]
    [Arguments(429, "")]
    [Arguments(500, "Try again")]
    [Arguments(203, "")]
    [Arguments(302, "")]
    public async Task A_check_that_does_not_say_yes_asks_nothing(int status, string says)
    {
        var wire = new Wire { OnCheck = () => Task.FromResult(Wire.Answered(status)) };
        using var phone = await OpenAsync(wire);
        var page = await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        await page.CheckAsync();
        await Assert.That((Starts(phone).Asking, page.IsChecking)).IsEqualTo((null, false));
        await Assert.That(page.Problem!).Contains("othing was started").And.Contains(says);
        await Assert.That(wire.Written).IsEmpty();

        // Nothing was started, so it can be tried again.
        await Assert.That(page.WhyNot).IsNull();
        page.Choose(DeployPick.Version, "v2.7.1");
        await Assert.That(page.Problem).IsNull();
    }

    /// <summary>The app was left, or the screen closed, before Azure DevOps answered the check.</summary>
    [Test]
    [Arguments("left")]
    [Arguments("back")]
    [Arguments("switch")]
    [Arguments("no profile")]
    public async Task A_late_check_asks_nothing(string how)
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>();
        var wire = new Wire { OnCheck = () => answer.Task };
        using var phone = await OpenAsync(wire);
        var starts = Starts(phone);
        var page = await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        var check = page.CheckAsync();
        await Assert.That(page.IsChecking).IsTrue();
        Interrupt(phone, null, how);
        answer.SetResult(Json("""{"id":-1,"state":"unknown"}"""));
        await check;
        await Assert.That((starts.Asking, phone.App.Navigation.Stack.Any(s => s is DeployAskScreen))).IsEqualTo((null, false));
        await Assert.That(wire.Written).IsEmpty();
        if (how == "left")
        {
            await Assert.That(page.Problem).IsEqualTo(DeploymentStarts.CheckAgain);
        }
    }

    /// <summary>A check of a screen that was closed asks nothing over a new one of the same target.</summary>
    [Test]
    public async Task A_check_is_of_the_screen_it_was_tapped_on()
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>();
        var wire = new Wire { OnCheck = () => answer.Task };
        using var phone = await OpenAsync(wire);
        var check = (await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hotfix")).CheckAsync();
        phone.App.Back();
        phone.App.Session!.Keep(phone.App.Navigation.Stack);
        phone.App.Navigation.Push(new DeployScreen(DeployKind.Deploy, OnProd));
        var next = Page(phone, DeployKind.Deploy, OnProd);
        await Assert.That((next.IsChecking, next.WhyNot)).IsEqualTo((false, "The check before this one is not answered yet."));
        answer.SetResult(Json("""{"id":-1,"state":"unknown"}"""));
        await check;
        await Assert.That((Starts(phone).Asking, phone.App.Navigation.Top, next.Problem, next.WhyNot)).IsEqualTo(
            (null, new DeployScreen(DeployKind.Deploy, OnProd), null, null));
    }

    /// <summary>With a choice open the question does not come up over it: it says to check again. Choosing something else ends the check.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_check_answered_under_a_choice_asks_nothing(bool chooses)
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>();
        var wire = new Wire { OnCheck = () => answer.Task };
        using var phone = await OpenAsync(wire);
        var page = await ChooseAsync(phone, DeployKind.Deploy, OnProd, "Hotfix");
        var check = page.CheckAsync();
        phone.App.Navigation.Push(new DeployPickSheet(new DeployScreen(DeployKind.Deploy, OnProd), DeployPick.Version));
        if (chooses)
        {
            phone.App.Back();
            page.Choose(DeployPick.Version, "v2.7.1");
        }

        answer.SetResult(Json("""{"id":-1,"state":"unknown"}"""));
        await check;
        await Assert.That((Starts(phone).Asking, page.Problem)).IsEqualTo((null, chooses ? null : DeploymentStarts.CheckAgain));
        await Assert.That(page.WhyNot).IsNull();
    }

    private static void Interrupt(InventedApp phone, DeployQuestion? question, string how)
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
            case "profile":
                phone.App.Profiles.Choose("team.json", Encoding.UTF8.GetBytes(_profile.Replace("\"Hotfix\"", "\"Hurry\"", StringComparison.Ordinal)));
                break;
            case "no profile":
                phone.App.Profiles.Remove(phone.App.Session!.Saved.ProjectId);
                break;
            case "switch":
                phone.App.TurnDeploymentsOff();
                break;
            case "name":
                question!.Names[0].Typed = "Pro";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(how), how, null);
        }
    }

    private static void Change(Wire wire, string what)
    {
        switch (what)
        {
            case "another version runs there":
                wire.Rewrite = static (path, text) => WithNewerRun(path, text, 9119, "refs/tags/v2.6.8");
                wire.OnRead = ("/builds/9199/timeline", static async () => Json(await File.ReadAllTextAsync(Path.Combine(InventedPhone.Fixtures("default"), "deployments", "timeline-9119.json"))));
                break;
            case "one is on its way since":
                wire.Rewrite = null;
                break;
            case "one is not on its way any more":
                wire.Rewrite = static (path, text) => WithoutRun(path, text, 9129);
                break;
            case "another tag's commit":
                wire.Rewrite = static (path, text) => Tags(path, text, tag => (tag["objectId"], tag["peeledObjectId"]) = (new string('b', 40), new string('b', 40)));
                break;
            case "the tag is gone":
                wire.Rewrite = static (path, text) => path.Contains("/refs?", StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : text;
                break;
            case "the tag cannot be read":
                wire.OnRead = ("/refs?", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the runs cannot be read":
                wire.OnRead = ("tagFilters=Prod", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the unfinished runs cannot be read":
                wire.OnRead = ("statusFilter=notStarted", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "a run's stages cannot be read":
                wire.OnRead = ("/builds/9129/timeline", () => Task.FromResult(Wire.Answered(500)));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(what), what, null);
        }
    }

    private static string Tags(string path, string text, Action<JsonNode> change)
    {
        if (!path.Contains("/refs?", StringComparison.Ordinal))
        {
            return text;
        }

        var read = JsonNode.Parse(text)!;
        read["value"]!.AsArray().ToList().ForEach(tag => change(tag!));
        return read.ToJsonString();
    }

    private static string WithoutRun(string path, string text, int id)
    {
        if (!path.Contains("/builds?", StringComparison.Ordinal) || JsonNode.Parse(text) is not { } read || read["value"] is not JsonArray runs)
        {
            return text;
        }

        runs.Where(r => (int?)r!["id"] == id).ToList().ForEach(r => runs.Remove(r));
        return read.ToJsonString();
    }

    // A run once more, with another version and a number of its own.
    private static string WithNewerRun(string path, string text, int id, string at)
    {
        if (!path.Contains("/builds?", StringComparison.Ordinal) || JsonNode.Parse(text) is not { } read || read["value"] is not JsonArray runs
            || runs.FirstOrDefault(r => (int?)r!["id"] == id) is not { } run)
        {
            return text;
        }

        var newer = run.DeepClone();
        (newer["id"], newer["buildNumber"], newer["sourceBranch"], newer["queueTime"]) = (9199, "20261214.99", at, "2026-12-14T09:00:00Z");
        runs.Insert(0, newer);
        return read.ToJsonString();
    }

    private static byte[] Without(string property) =>
        With(profile => profile["environments"]!.AsArray().ToList().ForEach(e => e!.AsObject().Remove(property)));

    private static byte[] With(Action<JsonNode> change)
    {
        var profile = JsonNode.Parse(_profile, documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!;
        change(profile);
        return Encoding.UTF8.GetBytes(profile.ToJsonString());
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private static string Post(int pipeline) => $"POST /fabrikam-sample/Sample%20Project/_apis/pipelines/{pipeline}/runs?api-version=7.1";

    private static Task<bool> Yes(DeployQuestion question) => Task.FromResult(true);

    private static Task<bool> NotAsked(DeployQuestion question) => throw new InvalidOperationException("Android asked.");

    private static async Task<InventedApp> OpenAsync(Wire wire, byte[]? profile = null, bool isOn = true, Func<PhoneEnvironment, PhoneEnvironment>? environment = null)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around, environment: environment);
        await phone.App.StartAsync();
        phone.App.Profiles.Choose("team.json", profile ?? Encoding.UTF8.GetBytes(_profile));
        if (isOn)
        {
            await Assert.That(await phone.App.TurnDeploymentsOnAsync(() => Task.FromResult(true))).IsNull();
        }

        return phone;
    }

    private static DeploymentStarts Starts(InventedApp phone) => phone.App.Session!.Starts;

    private static DeploymentsPage Deployments(InventedApp phone) => phone.App.Session!.Team!.Deployments!;

    private static DeployPage Page(InventedApp phone, DeployKind kind, string target) => phone.App.Session!.Team!.Deploy(new DeployScreen(kind, target))!;

    // Opens the first screen, as a tap in the row's menu does, and chooses the mode.
    private static async Task<DeployPage> ChooseAsync(InventedApp phone, DeployKind kind, string target, string? mode = null)
    {
        phone.App.Navigation.Push(new DeployScreen(kind, target));
        var page = Page(phone, kind, target);
        await page.OpenAsync();
        if (mode is not null)
        {
            page.Choose(DeployPick.Mode, mode);
        }

        await Assert.That(page.WhyNot).IsNull();
        return page;
    }

    // Up to the question, with each name typed.
    private static async Task<DeployQuestion> AskAsync(InventedApp phone, DeployKind kind, string target, string? mode = null)
    {
        var page = await ChooseAsync(phone, kind, target, mode);
        await page.CheckAsync();
        var question = Starts(phone).Asking ?? throw new InvalidOperationException($"Not asked: {page.Problem}");
        question.Names.ToList().ForEach(n => n.Typed = n.Name);
        return question;
    }

    private static Task ConfirmAsync(InventedApp phone) => Starts(phone).ConfirmAsync(Starts(phone).Asking!, Yes);
}
