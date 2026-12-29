using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Links;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.Phone.Tests.Team;

/// <summary>What a team profile adds: what runs where and the versions, what is read for them, and what is said when something is not known.</summary>
public sealed class TeamPagesTests
{
    private const string Approvals = "/_apis/pipelines/approvals";

    private readonly WatchedPhone _watched = new();

    [Test]
    public async Task Without_a_profile_there_are_no_tabs_and_nothing_is_read()
    {
        using var phone = new InventedPhone();
        await Assert.That(phone.Session.Team).IsNull();
        phone.Session.Use(ConnectionProfile.None);
        await Assert.That(phone.Session.Team).IsNull();
        await Assert.That(phone.Requests).IsEmpty();
    }

    [Test]
    public async Task Each_tab_is_there_when_the_profile_has_what_it_needs()
    {
        using var phone = new InventedPhone();
        var all = ProfileOf("default");
        await Assert.That(TabsOf(all)).IsEquivalentTo([PipelinesTab.Runs, PipelinesTab.Deployments, PipelinesTab.Releases]);
        await Assert.That(TabsOf(all with { Versioning = null })).IsEquivalentTo([PipelinesTab.Runs, PipelinesTab.Deployments]);
        await Assert.That(TabsOf(all with { Deployments = null })).IsEquivalentTo([PipelinesTab.Runs, PipelinesTab.Releases]);

        IReadOnlyList<PipelinesTab> TabsOf(ConnectionProfile profile)
        {
            phone.Session.Use(profile);
            return phone.Session.Team!.Tabs;
        }
    }

    [Test]
    public async Task The_deployments_say_what_the_desktop_says_and_whose_approval_waits()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Deployments!;
        await page.OpenAsync();
        await Assert.That(phone.Unanswered).IsEmpty();
        await Assert.That(phone.Requests.Count).IsEqualTo(32);
        await Assert.That(page.Apps.Select(a => $"{a.Name}: {string.Join(", ", a.Rows.Select(r => r.Environment.Name))}")).IsEquivalentTo(
            ["orders-api: Test, Prod, Demo", "orders-api docs: Test", "web: Test, Prod, Demo", "search-indexer: Test, Prod"]);
        var orders = page.Apps[0].Rows;
        await Assert.That(orders[0].Spoken).IsEqualTo("Test: v2.7.1, 5d ago. v2.8.0 waits for you. main, 12 Dec approval timed out");
        await Assert.That(orders[1].Spoken).IsEqualTo("Prod: v2.7.1, 2d ago. v2.7.2 waits for others. API only. main, 8 Dec was rejected. 1 superseded waits for others, 1 more queued");
        await Assert.That(orders.Select(r => (r.Environment.Tone, r.Status))).IsEquivalentTo(
            [(BadgeTone.Orange, StatusKind.Waiting), (BadgeTone.Green, StatusKind.Waiting), (BadgeTone.Teal, StatusKind.Failed)]);

        // The next read keeps what does not change.
        var requests = phone.Requests.Count;
        await page.RefreshAsync();
        await Assert.That(phone.Requests.Count - requests).IsEqualTo(14);
    }

    /// <summary>Every state a row can have: it opens the run that its first line is about, else the one that runs there.</summary>
    [Test]
    public async Task A_tap_opens_the_run_that_is_said_first()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Deployments!;
        await page.OpenAsync();
        var opens = page.Apps.SelectMany(a => a.Rows.Select(r => $"{a.Name}/{r.Environment.Name} {(r.Card.Lines.Count > 0 ? r.Card.Lines[0].Text : "runs")}: {(r.Opens as RunScreen)?.Id}"));
        await Assert.That(opens).IsEquivalentTo(
        [
            "orders-api/Test waits for you: 9131",
            "orders-api/Prod waits for others: 9129",
            "orders-api/Demo failed: 9119",
            "orders-api docs/Test runs: 9126",
            "web/Test is deploying: 9133",
            "web/Prod waits for you: 9130",
            "web/Demo failed: 9118",
            "search-indexer/Test runs: 9161",
            "search-indexer/Prod runs: 9160",
        ]);

        // And the run's page is that run.
        foreach (var target in page.Targets)
        {
            var row = page.Apps.Single(a => a.Name == target.Target.App).Rows.Single(r => r.Environment.Name == target.Target.Environment);
            var run = target.Deployments.Single(d => d.RunId == ((RunScreen)row.Opens!).Id);
            var said = row.Card.Lines.Count > 0 ? row.Card.Lines[0].Label! : row.Card.Version;
            await Assert.That(said == run.Label || run.Version is null && said.StartsWith("main, ", StringComparison.Ordinal)).IsTrue().Because($"{said} is not {run.Label}");
        }
    }

    [Test]
    public async Task A_target_without_a_deployment_is_not_known_and_opens_nothing()
    {
        using var phone = new InventedPhone(fixtures: "five-environments");
        var team = Use(phone, "five-environments");
        await Assert.That(team.Tabs).IsEquivalentTo([PipelinesTab.Runs, PipelinesTab.Deployments]);
        await team.Deployments!.OpenAsync();
        await Assert.That(phone.Unanswered).IsEmpty();
        var apps = team.Deployments.Apps;
        await Assert.That(apps[0].Rows.Select(r => r.Environment.Name)).IsEquivalentTo(["Shared sandbox", "Integration testing", "Acceptance for partners", "Staging", "Live"]);

        // A colour without a badge of its own is a dot beside a neutral one.
        await Assert.That(apps[0].Rows.Count(r => r.Environment is { Tone: BadgeTone.Neutral, Colour: not null })).IsEqualTo(2);
        var empty = apps.Single(a => a.Name == "archive-viewer").Rows.Single();
        await Assert.That(empty.Spoken).IsEqualTo("Live: not known, no deployment among the runs read");
        await Assert.That((empty.Opens, empty.Status)).IsEqualTo((null, StatusKind.Neutral));
    }

    /// <summary>
    /// Every run on its way is told as the desktop tells it: its rules on the same list, with nothing sent from here. The
    /// list alone would say that a CI build is queued for every environment.
    /// </summary>
    [Test]
    [Arguments("default")]
    [Arguments("runs-on-their-way")]
    [Arguments("five-environments")]
    public async Task The_runs_on_their_way_are_told_as_on_the_desktop(string set)
    {
        using var phone = new InventedPhone(time: _watched.Time, fixtures: set);
        var team = Use(phone, set);
        var page = team.Deployments!;
        await (team.Releases?.OpenAsync() ?? page.OpenAsync());
        await Assert.That(phone.Unanswered).IsEmpty();
        var (connection, list) = (team.Connection, page.Runs.Value!.List);
        var profile = connection.Profile;
        var desktop = DeploymentRules.StateOfAll(DeploymentOverlay.Apply(list, profile, StartedRuns.For(connection)), profile);
        await Assert.That(CardsOf(page.Targets)).IsEquivalentTo(CardsOf(desktop), CollectionOrdering.Matching);
        await Assert.That(page.Apps.SelectMany(a => a.Rows).Select(r => r.Card.Spoken).Order()).IsEquivalentTo(CardsOf(desktop).Order(), CollectionOrdering.Matching);
        await Assert.That(CardsOf(DeploymentRules.StateOfAll(list, profile)).SequenceEqual(CardsOf(desktop))).IsEqualTo(set != "runs-on-their-way");
        if (team.Releases is not { } releases)
        {
            return;
        }

        // The cells and a version's page speak of the same targets.
        var deployed = VersionDeployments.Of(desktop, profile);
        foreach (var row in releases.Groups!.SelectMany(g => g.Rows.Concat(g.Hotfixes)).Where(r => !r.IsNext))
        {
            var tag = releases.Versions.Value!.Tags.Single(t => t.Name == row.Name);
            var lines = row.Cells.Select(c => EnvironmentLine.Of(tag.Version, tag.Date, c.Environment.Name, deployed)).ToList();
            await Assert.That(row.Cells.Select(c => c.Sentence)).IsEquivalentTo(lines.Select(l => l.Sentence), CollectionOrdering.Matching);
            await Assert.That(row.Cells.Select(c => c.Status)).IsEquivalentTo(lines.Select(l => l.Ran ? l.Status : (StatusKind?)null), CollectionOrdering.Matching);
            await Assert.That(team.Release(row.Name)!.Facts.Select(f => f.Text)).IsEquivalentTo(
                lines.SelectMany(l => l.Ran ? l.Lines.Select(x => x.Text) : [l.Text]).Select(WordText.Capital), CollectionOrdering.Matching);
        }

        IEnumerable<string> CardsOf(IEnumerable<TargetDeployments> targets) => targets.Select(t => DeploymentCard.Of(t, _watched.Time.GetUtcNow(), page.WhoseIs).Spoken);
    }

    /// <summary>The version before one whose stage was run again is not said to run there.</summary>
    [Test]
    public async Task What_runs_where_a_stage_was_run_again_is_not_known()
    {
        using var phone = new InventedPhone(fixtures: "run-again");
        var team = Use(phone);
        await team.Deployments!.OpenAsync();
        await Assert.That(phone.Unanswered).IsEmpty();

        var card = DeploymentCard.Of(team.Deployments.Targets.Single(t => t.Key == "orders-api/Prod"), phone.Time.GetUtcNow(), team.Deployments.WhoseIs);
        await Assert.That((card.Version, card.Since)).IsEqualTo(("not known", "since v2.7.1 was run again"));

        // Demo's was run again too, and is known to have it: the card and the version's cell and page say the same.
        var demo = DeploymentCard.Of(team.Deployments.Targets.Single(t => t.Key == "orders-api/Demo"), phone.Time.GetUtcNow(), team.Deployments.WhoseIs);
        await Assert.That((demo.Version, demo.Lines.Any(l => l is { Label: "v2.7.0", Text: "failed" }))).IsEqualTo(("v2.7.0", true));
        await team.Releases!.OpenAsync();
        var cell = team.Releases.Groups!.SelectMany(g => g.Rows.Concat(g.Hotfixes)).Single(r => r.Name == "v2.7.0").Cells.Single(c => c.Environment.Name == "Demo");
        await Assert.That((cell.Status, cell.Sentence)).IsEqualTo((StatusKind.Succeeded, "deployed, runs now; later attempt: failed"));

        // Asked for once, and not again.
        await team.Deployments.RefreshAsync();
        await Assert.That(phone.Requests.Count(r => r.Contains("/9119/timeline/", StringComparison.Ordinal))).IsEqualTo(1);
    }

    /// <summary>What the four runs of that set are, one by one.</summary>
    [Test]
    public async Task A_run_goes_only_where_it_is_known_to_go()
    {
        using var phone = new InventedPhone(fixtures: "runs-on-their-way");
        var team = Use(phone, "runs-on-their-way");
        var page = team.Deployments!;
        await page.OpenAsync();
        var targets = page.Targets.ToDictionary(t => t.Key);
        await Assert.That(page.Runs.Value!.List.Runs.Take(4).Select(r => r.Id)).IsEquivalentTo([9184, 9183, 9182, 9181]);
        var all = page.Targets.SelectMany(t => t.Incoming.Select(d => (t.Key, Run: d)).Concat(t.Superseded.Select(s => (t.Key, Run: s.Deployment)))).ToList();

        // A CI build and a pull request's build are on their way to nowhere, and supersede no approval that waits.
        await Assert.That(all.Where(d => d.Run.RunId is 9181 or 9182)).IsEmpty();
        await Assert.That(targets["orders-api/Test"].Incoming.Single().RunId).IsEqualTo(9131);
        await Assert.That(targets["orders-api/Test"].Superseded.Any(s => s.Deployment.RunId == 9131)).IsFalse();

        // One that was just queued is there before its timeline says anything.
        await Assert.That(all.Where(d => d.Run.RunId == 9183).Select(d => (d.Key, d.Run.State, d.Run.MayGoTo))).IsEquivalentTo([("orders-api docs/Test", DeployStageState.Queued, (string?)null)]);

        // Of two modes that fit, only what both deploy is sure.
        await Assert.That(all.Where(d => d.Run.RunId == 9184).Select(d => (d.Key, d.Run.MayGoTo))).IsEquivalentTo([("orders-api/Prod", "Prod"), ("orders-api/Demo", (string?)null)]);

        // What still waits is what the approvals are asked for: nothing was answered, so a return reads nothing more.
        var requests = phone.Requests.Count;
        await page.OpenAsync();
        await Assert.That(phone.Requests.Count - requests).IsEqualTo(1);
    }

    [Test]
    public async Task While_one_waits_a_return_asks_only_for_the_approvals_and_an_answer_reads_the_rest()
    {
        var isAnswered = false;
        using var phone = _watched.Open(path => isAnswered && path.EndsWith(Approvals, StringComparison.Ordinal) ? Json("""{"count":0,"value":[]}""") : null);
        var page = Use(phone).Deployments!;
        await page.OpenAsync();
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo(["GET /fabrikam-sample/Sample Project/_apis/pipelines/approvals"]);

        isAnswered = true;
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked.Count).IsGreaterThan(5);
        await Assert.That(page.Apps.SelectMany(a => a.Rows).Any(r => r.Spoken.Contains("waits for you", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>A return asks only for the approvals; pulling down meanwhile reads all of it when that is over, once.</summary>
    [Test]
    public async Task Pulling_down_during_another_read_reads_everything_after_it()
    {
        TaskCompletionSource? hold = null;
        using var phone = _watched.Open(around: inner => new WaitingNetwork(inner, _ => hold?.Task ?? Task.CompletedTask));
        var team = Use(phone);
        await team.Releases!.OpenAsync();
        var release = team.Release("v2.8.0")!;
        await release.OpenAsync();
        var whole = await CountAsync(team.Deployments!.RefreshAsync);
        await Assert.That(whole).IsGreaterThan(10);
        await Assert.That(await PulledAsync(team.Deployments.OpenAsync, team.Deployments.RefreshAsync)).IsEqualTo(whole + 1);
        whole = await CountAsync(team.Releases.RefreshAsync);
        await Assert.That(await PulledAsync(team.Releases.OpenAsync, team.Releases.RefreshAsync)).IsEqualTo(whole + 1);
        whole = await CountAsync(release.RefreshAsync);
        await Assert.That(await PulledAsync(release.OpenAsync, release.RefreshAsync)).IsEqualTo(whole + 1);

        // The read that runs is the page's of another tab.
        whole = await CountAsync(team.Releases.RefreshAsync);
        await Assert.That(await PulledAsync(team.Deployments.OpenAsync, team.Releases.RefreshAsync)).IsEqualTo(whole + 1);

        async Task<int> CountAsync(Func<Task> read)
        {
            _watched.Clear();
            await read();
            return _watched.Asked.Count;
        }

        Task<int> PulledAsync(Func<Task> open, Func<Task> pull) => CountAsync(async () =>
        {
            hold = new();
            var opened = open();
            var pulled = Task.WhenAll(pull(), pull());
            await Assert.That(pulled.IsCompleted).IsFalse();
            hold.SetResult();
            hold = null;
            await Task.WhenAll(opened, pulled);
        });
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.InternalServerError)]
    public async Task Without_the_approvals_it_only_waits(HttpStatusCode refused)
    {
        using var phone = _watched.Open(path => path.EndsWith(Approvals, StringComparison.Ordinal) ? new HttpResponseMessage(refused) : null);
        var team = Use(phone);
        await team.Deployments!.OpenAsync();
        await Assert.That(team.Deployments.Runs.Trouble).IsNull();
        await Assert.That(team.Deployments.Apps[0].Rows[0].Spoken).StartsWith("Test: v2.7.1, 5d ago. v2.8.0 waits for approval.");
        var release = team.Release("v2.8.0")!;
        await release.OpenAsync();
        await Assert.That(release.Attention!.Title).IsEqualTo("Waits for approval on Test");
        await Assert.That(release.MyWaits).IsEmpty();
    }

    /// <summary>A version's contents are kept for as long as the app runs, but not past a change of a state in them.</summary>
    [Test]
    public async Task What_a_version_holds_follows_a_changed_state()
    {
        using var phone = _watched.Open();
        var team = Use(phone);
        await team.Releases!.OpenAsync();
        var release = team.Release("v2.8.0")!;
        await release.OpenAsync();
        var head = release.Contents.Value!.Groups[0].Head;
        var item = phone.Session.WorkItem(head.Id);
        await item.OpenAsync();
        var move = phone.Session.States.ChoicesOf(item).First(c => c.Move?.AsksFirst == false).Move!;
        await phone.Session.States.TapAsync(move);
        await Assert.That(item.Read.Value!.Item.State).IsEqualTo(move.Target.Name);
        await Assert.That(release.Contents.Value.Groups[0].Head.State).IsEqualTo(move.Target.Name);
        await Assert.That(release.Contents.IsOutdated).IsTrue();
        await release.OpenAsync();
        await Assert.That(release.Contents.IsOutdated).IsFalse();
        await Assert.That(release.Contents.Value.Groups[0].Head.State).IsEqualTo(move.Target.Name);
    }

    [Test]
    public async Task What_was_kept_says_less_until_it_is_read()
    {
        var asked = new TaskCompletionSource();
        using var phone = _watched.Open();
        var first = Use(phone);
        await first.Releases!.OpenAsync();
        await phone.Store.InUse;
        phone.Session.Use(ProfileOf("default"));
        await phone.Session.ShowStoredTeamAsync();
        var again = phone.Session.Team!;
        _watched.Clear();
        await Assert.That(again.Deployments!.Apps[0].Rows[0].Card.Lines[0].Text).IsEqualTo("waits for approval");
        await Assert.That(again.Releases!.Groups!.SelectMany(g => g.Rows).Count()).IsEqualTo(first.Releases.Groups!.SelectMany(g => g.Rows).Count());
        var release = again.Release("v2.8.0")!;
        await Assert.That((release.Attention!.Title, release.MyWaits.Count, release.Contents.Value)).IsEqualTo(("Waits for approval on Test", 0, null));
        await Assert.That(_watched.Asked).IsEmpty();
    }

    [Test]
    public async Task A_read_that_fails_keeps_the_versions_and_says_no_more_whose_approval_it_is()
    {
        var fails = false;
        using var phone = _watched.Open(_ => fails ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : null);
        var team = Use(phone);
        await team.Releases!.OpenAsync();
        fails = true;
        await team.Releases.RefreshAsync();
        await Assert.That(team.Deployments!.Runs.Trouble).IsNotNull();
        await Assert.That(team.Deployments.Apps[0].Rows[0].Card.Lines[0].Text).IsEqualTo("waits for approval");
        await Assert.That(team.Releases.Groups!.Count).IsEqualTo(3);
        await Assert.That(team.Release("v2.8.0")!.MyWaits).IsEmpty();
    }

    [Test]
    [Arguments(Pretend.NoPipelineScope, "The token may not read them (it needs Build: Read)")]
    [Arguments(Pretend.NoPipelineAccess, "The token may not read the deployments. It needs Build: Read")]
    public async Task Without_the_pipelines_the_versions_are_there_and_nothing_is_said_of_where_they_are(Pretend pretend, string words)
    {
        using var app = new InventedApp(startsConnected: true);
        app.Invented.Pretends = pretend;
        await app.App.StartAsync();
        app.App.Session!.Use(ProfileOf("default"));
        var team = app.App.Session.Team!;
        await team.Releases!.OpenAsync();
        await Assert.That(team.Deployments!.Runs.Trouble!.Text).Contains(words);
        await Assert.That(team.Deployments.Apps).IsEmpty();
        await Assert.That(team.Releases.Environments).IsEmpty();
        await Assert.That(team.Releases.Groups!.SelectMany(g => g.Rows)).IsNotEmpty();
        await Assert.That(team.Releases.Groups!.SelectMany(g => g.Rows.Concat(g.Hotfixes)).Any(r => r.Cells.Count > 0 || r.Note.Contains("deploy", StringComparison.Ordinal))).IsFalse();
        await Assert.That(team.Releases.NotKnown).IsEqualTo("Where each version is deployed is not known: the deployments could not be read.");
        var page = team.Release("v2.8.0")!;
        await page.OpenAsync();
        await Assert.That((page.Facts.Count, page.Attention, page.Items.Count)).IsEqualTo((0, null, 8));
    }

    [Test]
    public async Task Without_code_the_versions_name_what_the_token_needs_and_the_deployments_are_there()
    {
        using var app = new InventedApp(startsConnected: true);
        app.Invented.Pretends = Pretend.NoCodeScope;
        await app.App.StartAsync();
        app.App.Session!.Use(ProfileOf("default"));
        var team = app.App.Session.Team!;
        await team.Releases!.OpenAsync();
        await Assert.That(team.Releases.Versions.Trouble!.Text).Contains("Code: Read and Work Items: Read");
        await Assert.That(team.Releases.Groups).IsNull();
        await Assert.That(team.Deployments!.Apps.Count).IsEqualTo(4);
    }

    [Test]
    public async Task The_versions_are_grouped_by_sprint_as_on_the_desktop()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Releases!;
        await page.OpenAsync();
        await Assert.That(phone.Unanswered).IsEmpty();
        await Assert.That(page.Groups!.Select(g => $"{g.Title}. {g.Phase}")).IsEquivalentTo(
            ["Sprint 22, v2.7. Releasing, 2 days left", "Sprint 23, v2.8. Test, 5 days left", "Sprint 24, v2.9 expected. Development, 14 days left"]);
        var test = page.Groups![1];
        await Assert.That(test.Rows.Select(r => r.Spoken)).IsEquivalentTo(
            ["v2.8.0, Tagged Mon 14 Dec. Test: waiting for approval. Prod: queued. Demo: not deployed", "v2.8.1, Next · release/2.8 since v2.8.0, not tagged yet"]);
        await Assert.That(test.Rows[0].Cells.Select(c => c.Status)).IsEquivalentTo([StatusKind.Waiting, StatusKind.Running, (StatusKind?)null]);
        await Assert.That(test.Hotfixes.Select(r => r.Name)).IsEquivalentTo(["v2.6.8", "v2.6.7", "v2.6.6", "v2.6.5"]);

        // Another sprint comes from what was read.
        var requests = phone.Requests.Count;
        page.ShowEarlier();
        page.ShowLater();
        await Assert.That(page.Groups.Count).IsEqualTo(5);
        await Assert.That(phone.Requests.Count).IsEqualTo(requests);
    }

    /// <summary>The words are the buttons' names for TalkBack too.</summary>
    [Test]
    public async Task What_was_opened_is_put_away_again_without_a_request()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Releases!;
        await page.OpenAsync();
        var usual = page.Groups!.Select(g => g.Title).ToList();
        await Assert.That((page.HideEarlierText, page.HideLaterText)).IsEqualTo((null, null));
        var requests = phone.Requests.Count;

        page.ShowEarlier();
        page.ShowLater();
        await Assert.That((page.HideEarlierText, page.HideLaterText)).IsEqualTo(("Hide the earlier sprint", "Hide the later sprint"));
        await Assert.That((page.CanShowEarlier, page.CanShowLater)).IsEqualTo((false, false));

        var sprint = page.Groups![0];
        await Assert.That((sprint.Rows.Count, sprint.MoreOrFewer)).IsEqualTo((6, "Show 4 older versions"));
        page.ShowMoreOrFewer(sprint.Sprint);
        await Assert.That((page.Groups[0].Rows.Count, page.Groups[0].MoreOrFewer)).IsEqualTo((10, "Show fewer versions"));
        page.ShowMoreOrFewer(sprint.Sprint);
        await Assert.That((page.Groups[0].Rows.Count, page.Groups[0].MoreOrFewer)).IsEqualTo((6, "Show 4 older versions"));
        await Assert.That(page.Groups[1].MoreOrFewer).IsNull();

        page.HideLater();
        await Assert.That(page.Groups.Select(g => g.Title)).IsEquivalentTo([sprint.Title, .. usual], CollectionOrdering.Matching);
        await Assert.That((page.CanShowLater, page.HideLaterText)).IsEqualTo((true, null));
        page.HideEarlier();
        await Assert.That(page.Groups.Select(g => g.Title)).IsEquivalentTo(usual, CollectionOrdering.Matching);
        page.ShowEarlier();
        await Assert.That(page.Groups[0].Title).IsEqualTo(sprint.Title);
        await Assert.That(phone.Requests.Count).IsEqualTo(requests);
    }

    /// <summary>Every version that is shown opens its own page, whatever its state, and each run of it is the one that is said.</summary>
    [Test]
    public async Task Every_version_opens_with_its_own_state()
    {
        using var phone = new InventedPhone();
        var team = Use(phone);
        await team.Releases!.OpenAsync();
        foreach (var row in team.Releases.Groups!.SelectMany(g => g.Rows.Concat(g.Hotfixes)))
        {
            var page = team.Release(((ReleaseScreen)row.Opens).Version)!;
            await page.OpenAsync();
            await Assert.That((page.Name, page.IsFound, page.NotFound, page.Contents.Trouble)).IsEqualTo((row.Name, true, null, null));
            await Assert.That(page.Facts.Select(f => f.Environment.Name).Distinct()).IsEquivalentTo(row.Cells.Select(c => c.Environment.Name));
            await Assert.That(page.Facts.Where(f => f.Status is null).All(f => f.Opens is null)).IsTrue();
            foreach (var fact in page.Facts.Where(f => f.Opens is not null))
            {
                var run = team.Deployments!.Targets.SelectMany(t => t.Deployments).First(d => d.RunId == ((RunScreen)fact.Opens!).Id);
                await Assert.That(run.Label).IsEqualTo(page.Name);
            }
        }

        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task A_version_that_waits_for_me_leads_to_its_approval()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Release("v2.8.0")!;
        await page.OpenAsync();
        await Assert.That((page.About, page.Attention!.Title, page.Attention.Status)).IsEqualTo(("Tagged Mon 14 Dec 06:10 UTC", "Waits for your approval on Test", StatusKind.Waiting));
        var wait = page.MyWaits.Single();
        await Assert.That((wait.Place, wait.Approval, wait.Since)).IsEqualTo(("Test", Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"), new DateTimeOffset(2026, 12, 14, 6, 40, 0, TimeSpan.Zero)));
        await Assert.That(page.Facts.Select(f => $"{f.Environment.Name} {f.Text}")).IsEquivalentTo(["Test Waiting for approval", "Prod Queued", "Demo Not deployed"]);
        await Assert.That(page.Words!.Summary).IsEqualTo("7 work items · 10 commits");
        await Assert.That(page.Items.Count(i => i.IsUnder)).IsEqualTo(4);
        await Assert.That(page.Items.Single(i => i.Note is not null).Item.Id).IsEqualTo(4101);

        // It opens its page here again.
        await Assert.That(phone.Session.ScreenFor(page.Address)).IsEqualTo(new ReleaseScreen("v2.8.0"));

        // Between two tags nothing changes, so a return reads only whose approval it is.
        var requests = phone.Requests.Count;
        await page.OpenAsync();
        await Assert.That(phone.Requests.Count - requests).IsEqualTo(1);
    }

    [Test]
    public async Task A_version_that_is_not_there_says_so_only_when_the_tags_were_read()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Release("v9.9.9")!;
        await Assert.That(page.NotFound).IsNull();
        await page.OpenAsync();
        await Assert.That((page.NotFound, page.Attention, page.Facts.Count, page.Contents.Value)).IsEqualTo(("orders-api has no version tag v9.9.9.", null, 0, null));
        await Assert.That(page.Address.AbsoluteUri).EndsWith("?version=GTv9.9.9");
    }

    /// <summary>The tags are not read again within two minutes; a link to one that is younger asks for them, once.</summary>
    [Test]
    public async Task A_link_to_a_version_that_was_just_tagged_reads_the_tags_once_more()
    {
        var isTagged = false;
        using var phone = _watched.Open(path => !isTagged && path.EndsWith("/orders-api/refs", StringComparison.Ordinal) ? Json(TagsWithout("v2.8.0")) : null);
        var team = Use(phone);
        await team.Releases!.OpenAsync();
        await Assert.That(team.Releases.Versions.Value!.Tags.Select(t => t.Name)).DoesNotContain("v2.8.0");
        isTagged = true;
        _watched.Time.Advance(TimeSpan.FromSeconds(30));
        _watched.Clear();
        var page = team.Release("v2.8.0")!;
        var said = new List<string?>();
        page.Changed += () => said.Add(page.NotFound);
        await page.OpenAsync();
        await Assert.That((page.IsFound, page.Words!.Summary)).IsEqualTo((true, "7 work items · 10 commits"));
        await Assert.That(said.All(s => s is null)).IsTrue();
        await Assert.That(Refs()).IsEqualTo(1);

        // One that is not there: read once, however often the link is opened.
        _watched.Clear();
        var none = team.Release("v9.9.9")!;
        await none.OpenAsync();
        await Assert.That((none.NotFound, Refs())).IsEqualTo(("orders-api has no version tag v9.9.9.", 1));
        await none.OpenAsync();
        team.Keep([]);
        await Assert.That(ReferenceEquals(team.Release("v9.9.9"), none)).IsFalse();
        await team.Release("v9.9.9")!.OpenAsync();
        await Assert.That((team.Release("v9.9.9")!.NotFound, Refs())).IsEqualTo(("orders-api has no version tag v9.9.9.", 1));

        int Refs() => _watched.Asked.Count(a => a.EndsWith("/orders-api/refs", StringComparison.Ordinal));

        static string TagsWithout(string name)
        {
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "releases", "tags.json")))!;
            var list = tags["value"]!.AsArray();
            list.Remove(list.Single(t => (string?)t!["name"] == $"refs/tags/{name}"));
            return tags.ToJsonString();
        }
    }

    /// <summary>
    /// The team of <c>fixtures/other-team</c> has compliance checks and defects beside its requirements: what is under them is
    /// shown under them, as the desktop does with the same answers, also when the levels could first not be read.
    /// </summary>
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task The_work_items_are_under_the_types_of_the_teams_own_level(bool failsFirst, bool sprintsFirst)
    {
        var fails = failsFirst;
        var backlogs = 0;
        var commits = 0;
        using var phone = new InventedPhone(time: _watched.Time, fixtures: "other-team", network: inner => new FailingNetwork(inner) { Answer = AnswerOf });
        phone.Session.Use(ProfileOf("other-team") with { Versioning = new("ledger-service", "v{major}.{minor}.{patch}") });
        if (sprintsFirst)
        {
            await phone.Session.Sprints.OpenAsync();
            await Assert.That(backlogs).IsEqualTo(1);
        }

        var team = phone.Session.Team!;
        var page = team.Release("v1.1.0")!;
        await page.OpenAsync();
        await Assert.That(page.Contents.Trouble).IsNull();
        await Assert.That(ItemsOf(page).Contains("  6012")).IsEqualTo(!failsFirst);
        if (failsFirst)
        {
            fails = false;
            var before = commits;
            await page.OpenAsync();
            await Assert.That(commits).IsEqualTo(before);
        }
        else
        {
            // Read once, for every screen.
            await Assert.That(backlogs).IsEqualTo(1);
        }

        // The desktop has one connection, whose lists read the levels.
        var of = team.Connection;
        var desktop = new ActiveConnection(of.Session, of.Project, of.ProjectId, of.Team, of.TeamId, of.Profile);
        await TeamBacklog.GetAsync(desktop, _watched.Time, CancellationToken.None);
        var contents = await new LoadVersionContents(desktop, phone.Store, _watched.Time)
            .RunAsync(team.Releases!.Versions.Value!, page.Contents.Value!.Range, CancellationToken.None);
        await Assert.That(ItemsOf(page)).IsEquivalentTo(
            contents.Groups.SelectMany(g => g.Children.Select(c => $"  {c.Id}").Prepend($"{g.Head.Id}")), CollectionOrdering.Matching);
        await Assert.That(ItemsOf(page)).IsEquivalentTo(["6010", "  6011", "6020", "6021", "  6012"], CollectionOrdering.Matching);

        static IEnumerable<string> ItemsOf(ReleasePage page) => page.Items.Select(i => (i.IsUnder ? "  " : "") + i.Item.Id);

        HttpResponseMessage? AnswerOf(HttpRequestMessage request)
        {
            var body = request.Content?.ReadAsStringAsync().Result ?? "";
            switch (request.RequestUri!.AbsolutePath.Split('/')[^1])
            {
                case "backlogconfiguration":
                    backlogs++;
                    return fails ? new(HttpStatusCode.InternalServerError) : null;
                case "refs":
                    return Json($$"""{"value":[{"name":"refs/tags/v1.0.0","objectId":"{{new string('a', 40)}}"},{"name":"refs/tags/v1.1.0","objectId":"{{new string('b', 40)}}"}]}""");
                case "commitsbatch":
                    commits++;
                    return Json($$"""{"value":[{"commitId":"{{new string('b', 40)}}","committer":{"date":"2026-12-10T08:00:00Z"} }]}""");
                case "artifacturiquery":
                    var links = new JsonObject();
                    foreach (var uri in JsonNode.Parse(body)!["artifactUris"]!.AsArray())
                    {
                        links[(string)uri!] = JsonNode.Parse("""[{"id":6011},{"id":6012},{"id":6020}]""");
                    }

                    return Json(new JsonObject { ["artifactUrisQueryResult"] = links }.ToJsonString());
                case "workitemsbatch" when !body.Contains("[\"System.TeamProject\"]", StringComparison.Ordinal):
                    // Its chore 6012, moved from a requirement to a defect.
                    var items = JsonNode.Parse(File.ReadAllText(Path.Combine(InventedPhone.Fixtures("other-team"), "workitems", "batch.json")))!;
                    items["value"]!.AsArray().Single(i => (int)i!["id"]! == 6012)!["fields"]!["System.Parent"] = 6021;
                    return Json(items.ToJsonString());
                default:
                    return null;
            }
        }
    }

    /// <summary>No screen says who started a run, so nothing about that person is kept.</summary>
    [Test]
    public async Task Who_started_a_run_is_not_stored()
    {
        using var phone = new InventedPhone();
        var team = Use(phone);
        await team.Deployments!.OpenAsync();
        await phone.Store.InUse;
        var read = team.Deployments.Runs.Value!.List.Runs;
        await Assert.That(read[0].RequestedFor).IsNotEmpty();
        var stored = await phone.Store.GetAsync(team.Connection.CacheKey, LoadDeployments.SourceKey(team.Connection), TeamJsonContext.Default.DeploymentList);
        await Assert.That(stored!.Value.Runs.Count).IsEqualTo(read.Count);
        await Assert.That(stored.Value.Runs.All(r => r is { RequestedFor: "", RequestedForId: null, RequestedForDescriptor: null })).IsTrue();
        await Assert.That(WatchedPhone.TextIn(phone.Folder)).DoesNotContain(read[0].RequestedFor);
    }

    [Test]
    public async Task One_that_was_tagged_since_is_found_by_its_tag()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Release("next:2.8.0")!;
        await page.OpenAsync();
        await Assert.That((page.Name, page.IsFound)).IsEqualTo(("v2.8.0", true));
    }

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api?version=GTv2.8.0", "v2.8.0")]
    [Arguments("https://fabrikam-sample.visualstudio.com/Sample%20Project/_git/Orders-API?version=GTv2.8.0", "v2.8.0")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api?version=GTnightly", null)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/billing-web?version=GTv2.8.0", null)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Other/_git/orders-api?version=GTv2.8.0", null)]
    [Arguments("https://dev.azure.com/other/Sample%20Project/_git/orders-api?version=GTv2.8.0", null)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api?path=/README.md&version=GTv2.8.0", null)]
    public async Task A_link_is_a_version_only_when_the_profile_says_so(string address, string? version)
    {
        using var phone = new InventedPhone();
        var versioning = ProfileOf("default").Versioning;
        var screen = LinkScreens.For(new Uri(address), phone.Session.Saved, versioning);
        await Assert.That(screen).IsEqualTo(version is null ? null : new ReleaseScreen(version));
        await Assert.That(LinkScreens.For(new Uri(address), phone.Session.Saved)).IsNull();
    }

    [Test]
    public async Task The_time_that_is_shown_is_of_the_oldest_that_is_shown()
    {
        var fails = false;
        using var phone = _watched.Open(path => fails && path.Contains("/_apis/build/", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : null);
        var page = Use(phone).Releases!;
        await page.OpenAsync();
        var first = page.Deployments!.Runs.ReadAt;
        fails = true;
        _watched.Time.Advance(TimeSpan.FromMinutes(30));
        await page.RefreshAsync();
        await Assert.That(page.Versions.ReadAt!.Value).IsGreaterThan(first!.Value);
        await Assert.That(page.ReadAt).IsEqualTo(first);
    }

    /// <summary>After any failure, not only without a network, what stays on the screen says since when it is.</summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    public async Task What_could_not_be_read_again_says_since_when_it_is(HttpStatusCode refused)
    {
        var fails = "";
        using var phone = _watched.Open(path => fails.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(path.Contains) ? new HttpResponseMessage(refused) : null);
        var team = Use(phone);
        var (deployments, releases, release) = (team.Deployments!, team.Releases!, team.Release("v2.8.0")!);
        await release.OpenAsync();
        await Assert.That((deployments.Old, releases.Old, release.Old, release.OldContents)).IsEqualTo((null, null, null, null));
        var first = Trouble.Clock(_watched.Time.GetUtcNow(), _watched.Time);

        // Only where they are: the versions are of now.
        fails = "/_apis/build/";
        _watched.Time.Advance(TimeSpan.FromMinutes(30));
        await release.RefreshAsync();
        await Assert.That(deployments.Old).IsEqualTo($"These are from {first}.");
        await Assert.That(releases.Old).IsEqualTo($"Where they are deployed is from {first}.");
        await Assert.That((release.Old, release.OldContents)).IsEqualTo(($"Where it is deployed is from {first}.", null));

        // Both, and another day.
        fails = "/_apis/";
        _watched.Time.Advance(TimeSpan.FromDays(1));
        await releases.RefreshAsync();
        await Assert.That(deployments.Old).IsEqualTo($"These are from {(first.Contains(' ', StringComparison.Ordinal) ? first : $"yesterday {first}")}.");
        await Assert.That(releases.Old!).StartsWith("The versions are from yesterday ").And.Contains(", where they are deployed from yesterday ");

        // Until all of it is read again.
        fails = "";
        _watched.Time.Advance(TimeSpan.FromHours(1));
        await release.RefreshAsync();
        await Assert.That((deployments.Old, releases.Old, release.Old, release.OldContents)).IsEqualTo((null, null, null, null));
    }

    [Test]
    public async Task What_is_in_a_version_says_since_when_it_is_too()
    {
        var fails = false;
        using var phone = _watched.Open(path => fails && path.EndsWith("/commitsbatch", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : null);
        var release = Use(phone).Release("v2.8.0")!;
        await release.OpenAsync();
        var first = Trouble.Clock(_watched.Time.GetUtcNow(), _watched.Time);
        fails = true;
        _watched.Time.Advance(TimeSpan.FromMinutes(5));
        await release.RefreshAsync();
        await Assert.That((release.Old, release.OldContents, release.Items.Count)).IsEqualTo((null, $"What is in it is from {first}.", 8));
    }

    /// <summary>A link opens the page alone, so it says itself that what it shows was kept; the first read ends that.</summary>
    [Test]
    public async Task A_version_from_what_was_kept_says_since_when_it_is_until_it_is_read()
    {
        using var phone = _watched.Open();
        await Use(phone).Releases!.OpenAsync();
        await phone.Store.InUse;
        var first = Trouble.Clock(_watched.Time.GetUtcNow(), _watched.Time);
        _watched.Time.Advance(TimeSpan.FromMinutes(5));
        phone.Session.Use(ProfileOf("default"));
        await phone.Session.ShowStoredTeamAsync();
        var release = phone.Session.Team!.Release("v2.8.0")!;
        await Assert.That(release.Old).IsEqualTo($"This is from {first}.");
        await release.OpenAsync();
        await Assert.That(release.Old).IsNull();
    }

    /// <summary>One that an environment went past is not one that nothing deployed: the desktop writes "skipped", never a dash.</summary>
    [Test]
    public async Task A_skipped_version_says_so()
    {
        using var phone = new InventedPhone();
        var team = Use(phone);
        await team.Releases!.OpenAsync();
        var cells = team.Releases.Groups!.SelectMany(g => g.Rows.Concat(g.Hotfixes)).SelectMany(r => r.Cells.Select(c => (r.Name, Cell: c))).ToList();
        var skipped = cells.Where(c => c.Cell.Sentence.StartsWith("skipped", StringComparison.Ordinal)).ToList();
        await Assert.That(skipped.Select(c => $"{c.Name} {c.Cell.Environment.Name}")).Contains("v2.6.3 Prod");
        await Assert.That(skipped.All(c => c.Cell is { Word: "skipped", Status: null })).IsTrue();
        await Assert.That(cells.Except(skipped).All(c => c.Cell.Word is null)).IsTrue();
        await Assert.That(team.Release("v2.6.3")!.Facts.Single(f => f.Environment.Name == "Prod").Text).IsEqualTo("Skipped");
    }

    [Test]
    public async Task The_requests_of_each_screen()
    {
        using var phone = new InventedPhone();
        var team = Use(phone);
        var counts = new List<int>();
        await CountAsync(phone, team.Releases!.OpenAsync());
        await CountAsync(phone, team.Releases.RefreshAsync());
        var page = team.Release("v2.8.0")!;
        await CountAsync(phone, page.OpenAsync());
        await CountAsync(phone, page.RefreshAsync());
        await Assert.That(string.Join(", ", counts)).IsEqualTo("38, 16, 20, 20");

        using var other = new InventedPhone();
        counts.Clear();
        await CountAsync(other, Use(other).Release("v2.8.0")!.OpenAsync());
        await Assert.That(string.Join(", ", counts)).IsEqualTo("57");

        async Task CountAsync(InventedPhone of, Task read)
        {
            await read;
            counts.Add(of.Requests.Count - counts.Sum());
        }
    }

    [Test]
    public async Task A_version_is_restored_after_the_app_was_stopped()
    {
        var before = new Navigation();
        before.Go(Place.Pipelines);
        before.Push(new ReleaseScreen("next:2.8.1"));
        var after = new Navigation();
        after.Restore(before.Save());
        await Assert.That(after.Top).IsEqualTo(new ReleaseScreen("next:2.8.1"));
    }

    [Test]
    public async Task No_other_screen_reads_more_with_a_profile()
    {
        using var without = new InventedPhone(time: _watched.Time);
        using var with = new InventedPhone(time: _watched.Time);
        Use(with);
        foreach (var phone in new[] { without, with })
        {
            await phone.Session.RefreshAsync(Place.MyWork, pulled: true);
            await phone.Session.Sprints.OpenAsync();
            await phone.Session.Pipelines.OpenAsync();
        }

        await Assert.That(with.Requests.Order()).IsEquivalentTo(without.Requests.Order());
    }

    internal static ConnectionProfile ProfileOf(string set) =>
        ProfileReader.TryRead(TextOf(set), set, out var profile, out var error) ? profile.ConnectionProfile : throw new InvalidOperationException(error);

    /// <summary>The connection of a set's manifest, which is a profile too.</summary>
    internal static string TextOf(string set)
    {
        using var manifest = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(InventedPhone.Fixtures(set), "manifest.json")), new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return manifest.RootElement.GetProperty("connection").GetRawText();
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, System.Text.Encoding.UTF8, "application/json") };

    private static TeamPages Use(InventedPhone phone, string set = "default")
    {
        phone.Session.Use(ProfileOf(set));
        return phone.Session.Team!;
    }
}
