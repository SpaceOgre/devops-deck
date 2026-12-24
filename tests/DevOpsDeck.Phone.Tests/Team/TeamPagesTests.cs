using System.Net;
using System.Text.Json;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Links;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;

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
    public async Task A_version_that_waits_for_me_leads_to_its_run_in_the_browser()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Release("v2.8.0")!;
        await page.OpenAsync();
        await Assert.That((page.About, page.Attention!.Title, page.Attention.Status)).IsEqualTo(("Tagged Mon 14 Dec 06:10 UTC", "Waits for your approval on Test", StatusKind.Waiting));
        var wait = page.MyWaits.Single();
        await Assert.That((wait.Place, wait.Run.Query, wait.Since)).IsEqualTo(("Test", "?buildId=9131", new DateTimeOffset(2026, 12, 14, 6, 40, 0, TimeSpan.Zero)));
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
        await Assert.That(string.Join(", ", counts)).IsEqualTo("38, 16, 18, 20");

        using var other = new InventedPhone();
        counts.Clear();
        await CountAsync(other, Use(other).Release("v2.8.0")!.OpenAsync());
        await Assert.That(string.Join(", ", counts)).IsEqualTo("55");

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
