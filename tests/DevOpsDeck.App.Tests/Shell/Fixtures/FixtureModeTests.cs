using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell.Fixtures;

/// <remarks>
/// Runs on one thread with its own synchronization context, as the app's UI thread: the pages' sync sources then
/// apply their lists one at a time, as they do in the app, instead of from two pool threads at once.
/// </remarks>
[TestExecutor<DedicatedThreadExecutor>]
public class FixtureModeTests
{
    private static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "fixtures", "default");

    [Test]
    public async Task The_default_fixtures_start_connected_in_a_temporary_folder()
    {
        using var fixtures = Load();
        var settings = new SettingsStore(fixtures.Paths.SettingsFile);
        var secrets = new InMemorySecretStore();

        fixtures.Seed(settings, secrets, ThemePreference.Light);

        await Assert.That(fixtures.Paths.DataDirectory).StartsWith(Path.GetTempPath());
        await Assert.That(settings.Current.Theme).IsEqualTo(ThemePreference.Light);
        await Assert.That(settings.Current.Connection!.Team).IsEqualTo("Sample Project Team");
        await Assert.That(secrets.Read("pat/fabrikam-sample")).IsEqualTo(FixtureMode.Token);
    }

    [Test]
    public async Task The_default_fixtures_answer_every_call_of_the_connect_and_home_pages()
    {
        using var fixtures = Load();
        using var http = new HttpClient(fixtures.Handler, disposeHandler: false);
        using var snapshots = SqliteSnapshotStore.InMemory();
        var settings = new SettingsStore(fixtures.Paths.SettingsFile);
        var secrets = new InMemorySecretStore();
        fixtures.Seed(settings, secrets, ThemePreference.Dark);
        var connection = new ConnectionService(settings, secrets, new SyncEngine(snapshots, TimeProvider.System, new AppVisibility()), http);

        await Assert.That(connection.LoadSaved()).IsTrue();
        await connection.VerifyAsync();
        await Assert.That(connection.State).IsEqualTo(ConnectionState.Connected);
        await Assert.That(connection.SignedInAs).IsEqualTo("Alex Example");

        var sprints = await LoadSprints.RunAsync(connection.Primary!, CancellationToken.None);
        await Assert.That(sprints).Count().IsEqualTo(6);
        await Assert.That(connection.Primary!.Profile.Release!.ReleasingDays).IsEqualTo(4);

        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Connect_goes_through_its_steps_on_the_fixtures_and_shows_each_failure()
    {
        using var fixtures = new DefaultFixtures();
        using var test = TestServices.Over(fixtures.Handler);
        using var connect = new ConnectViewModel(test.Services, new RecordingNavigator());
        await ToProjectAsync("https://dev.azure.com/fabrikam-sample");
        await Assert.That(connect.Error).IsNull();
        await Assert.That(connect.SignedInAs).IsEqualTo("Alex Example");
        await Assert.That(connect.ProjectChoices.All).Count().IsGreaterThanOrEqualTo(25);
        connect.ProjectChoices.Query = "åland";
        await Assert.That(connect.ProjectChoices.Matches.Select(p => p.Name)).IsEquivalentTo(["Åland Ferries"]);
        connect.ProjectChoices.Query = string.Empty;
        connect.SelectedProject = connect.ProjectChoices.All.Single(p => p.Name == "Sample Project");
        await connect.WhenLoadedAsync();
        await Assert.That(connect.SelectedTeam!.Name).IsEqualTo("Sample Project Team");

        await ToProjectAsync(ConnectViewModel.SampleAddress);
        await Assert.That(connect.SelectedTeam!.Name).IsEqualTo("Web Shop Team");
        await Assert.That(connect.Access.Missing).IsEqualTo("Test results will be missing.");

        await ToProjectAsync("https://dev.azure.com/fabrikam-locked");
        await Assert.That(connect.Error).Contains("did not accept the token");
        await ToProjectAsync("https://dev.azure.com/fabrikam-empty");
        await Assert.That(connect.Error).Contains("no projects");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();

        async Task ToProjectAsync(string address)
        {
            connect.StartOver();
            connect.Address = address;
            connect.Next();
            connect.Token = FixtureMode.Token;
            await connect.CheckTokenAsync();
            await connect.WhenLoadedAsync();
        }
    }

    [Test]
    public async Task The_manifests_now_starts_the_clock_and_the_default_fixture_shows_every_sprint_phase()
    {
        using var fixtures = Load();

        var now = fixtures.Time.GetUtcNow();

        await Assert.That(fixtures.Manifest.Now).IsEqualTo(new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero));
        await Assert.That(now - fixtures.Manifest.Now!.Value).IsBetween(TimeSpan.Zero, TimeSpan.FromMinutes(1));

        using var http = new HttpClient(fixtures.Handler, disposeHandler: false);
        using var snapshots = SqliteSnapshotStore.InMemory();
        var settings = new SettingsStore(fixtures.Paths.SettingsFile);
        var secrets = new InMemorySecretStore();
        fixtures.Seed(settings, secrets, ThemePreference.Dark);
        var connection = new ConnectionService(settings, secrets, new SyncEngine(snapshots, fixtures.Time, new AppVisibility()), http);
        connection.LoadSaved();
        var sprints = await LoadSprints.RunAsync(connection.Primary!, CancellationToken.None);
        var phases = SprintPhaseRules.Relevant(sprints, SprintPhaseRules.Today(fixtures.Time), SprintRhythm.Of(connection.Primary!.Profile));

        await Assert.That(phases.Select(p => p.Phase!.Value)).IsEquivalentTo(
            [SprintPhase.Releasing, SprintPhase.Test, SprintPhase.Development], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_fixture_clock_runs_on_from_its_start()
    {
        var real = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var clock = new FixtureClock(new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero), real);

        real.Advance(TimeSpan.FromMinutes(5));

        await Assert.That(clock.GetUtcNow()).IsEqualTo(new DateTimeOffset(2026, 12, 14, 9, 35, 0, TimeSpan.Zero));
    }

    [Test]
    public async Task An_unmapped_request_fails_loudly()
    {
        using var fixtures = Load();
        using var http = new HttpClient(fixtures.Handler, disposeHandler: false);
        var client = new CoreClient(new AdoHttp(http, fixtures.Organization, new DevOpsDeck.AzureDevOps.Auth.PatCredential(FixtureMode.Token)));

        var exception = await Assert.That(async () => await client.ListTeamsAsync("Nowhere").ToListAsync()).Throws<AdoApiException>();

        await Assert.That(exception!.ServerMessage).Contains("no fixture for GET _apis/projects/Nowhere/teams");
        await Assert.That(fixtures.Handler.Unmapped).IsEquivalentTo(["GET _apis/projects/Nowhere/teams"]);
    }

    [Test]
    public async Task Entries_can_name_a_query_and_a_method_and_the_most_specific_match_answers()
    {
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File("any.json"), "{ \"which\": \"any\" }");
        await File.WriteAllTextAsync(folder.File("mine.json"), "{ \"which\": \"mine\" }");
        await File.WriteAllTextAsync(folder.File("put.json"), "{ \"which\": \"put\" }");
        var organization = new Uri("https://dev.azure.com/o/");
        using var handler = new FixtureHandler(folder.Path, organization,
        [
            new FixtureResponse(null, "P Q/_apis/items", "any.json", null),
            new FixtureResponse(null, "P Q/_apis/items", "mine.json", null, "owner=a b&state=active"),
            new FixtureResponse("PUT", "P Q/_apis/items", "put.json", null),
        ]);
        using var http = new HttpClient(handler);

        async Task<string> Send(HttpMethod method, string relative) =>
            await (await http.SendAsync(new HttpRequestMessage(method, new Uri(organization, relative)))).Content.ReadAsStringAsync();

        await Assert.That(await Send(HttpMethod.Get, "P%20Q/_apis/items?state=active&owner=a%20b&api-version=7.1")).Contains("mine");
        await Assert.That(await Send(HttpMethod.Get, "P%20Q/_apis/items?owner=someone&state=active")).Contains("any");
        await Assert.That(await Send(HttpMethod.Put, "P%20Q/_apis/items")).Contains("put");
        await Assert.That(handler.Unmapped).IsEmpty();
        await Send(HttpMethod.Patch, "P%20Q/_apis/items");
        await Assert.That(handler.Unmapped).IsEquivalentTo(["PATCH P Q/_apis/items"]);
        await Assert.That(handler.Requests).Count().IsEqualTo(4);
    }

    [Test]
    public async Task No_two_entries_of_the_default_fixtures_answer_the_same_request()
    {
        using var fixtures = Load();

        // The first one always answers, so a second is never served; one with "after" has its turn later.
        var twice = fixtures.Manifest.Responses!
            .GroupBy(r => $"{r.Method ?? "GET"} {r.Host}/{r.Path}?{r.Query} {string.Join(" + ", r.Body ?? [])} {r.After}", StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(r => r.File))}");

        await Assert.That(twice).IsEmpty();
    }

    [Test]
    public async Task An_answer_can_come_after_another_and_be_what_was_sent()
    {
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File("first.json"), "first");
        await File.WriteAllTextAsync(folder.File("then.json"), "then");
        var organization = new Uri("https://dev.azure.com/o/");
        using var handler = new FixtureHandler(folder.Path, organization,
        [
            new FixtureResponse(null, "P/_apis/item", "first.json", null),
            new FixtureResponse(null, "P/_apis/item", "then.json", null, After: 1),
            new FixtureResponse("PUT", "P/_apis/item", "first.json", null, Echo: true),
        ]);
        using var http = new HttpClient(handler);
        var item = new Uri(organization, "P/_apis/item");

        await Assert.That(await http.GetStringAsync(item)).IsEqualTo("first");
        await Assert.That(await http.GetStringAsync(item)).IsEqualTo("then");
        await Assert.That(await http.GetStringAsync(item)).IsEqualTo("then");
        using var sent = new StringContent("{ \"sent\": 1 }");
        using var answer = await http.PutAsync(item, sent);
        await Assert.That(await answer.Content.ReadAsStringAsync()).IsEqualTo("{ \"sent\": 1 }");
    }

    [Test]
    public async Task A_delay_holds_the_answer_in_the_app_and_never_in_tests()
    {
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File("slow.json"), "{ \"which\": \"slow\" }");
        var organization = new Uri("https://dev.azure.com/o/");
        using var handler = new FixtureHandler(folder.Path, organization,
        [
            new FixtureResponse(null, "P/_apis/items", "slow.json", null, Delay: 400),
            new FixtureResponse(null, "P/_apis/held", "slow.json", null, Delay: (int)TimeSpan.FromHours(1).TotalMilliseconds),
        ]);
        using var http = new HttpClient(handler);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await Assert.That(await http.GetStringAsync(new Uri(organization, "P/_apis/items"))).Contains("slow");
        await Assert.That(clock.ElapsedMilliseconds).IsGreaterThanOrEqualTo(350);

        handler.HonoursDelays = false;
        // Held for an hour if the delay counted: it answers at all, however busy the machine is.
        await Assert.That(await http.GetStringAsync(new Uri(organization, "P/_apis/held")).WaitAsync(TimeSpan.FromMinutes(1))).Contains("slow");
        // The default fixtures' only delayed entry is !4874's, the loading screenshot's.
        await Assert.That(Load().Manifest.Responses!.Where(r => r.Delay is > 0).Select(r => r.Path)).IsEquivalentTo(["Sample Project/_apis/git/pullrequests/4874"]);
    }

    [Test]
    public async Task A_body_picks_an_entry_an_entry_without_one_matches_as_before_and_an_unmatched_body_is_unmapped()
    {
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File("any.json"), "{ \"which\": \"any\" }");
        await File.WriteAllTextAsync(folder.File("preview.json"), "{ \"which\": \"preview\" }");
        await File.WriteAllTextAsync(folder.File("refused.json"), "{ \"which\": \"refused\" }");
        await File.WriteAllTextAsync(folder.File("run.json"), "{ \"which\": \"run\" }");
        var organization = new Uri("https://dev.azure.com/o/");
        using var handler = new FixtureHandler(folder.Path, organization,
        [
            // A path whose entries name no body: the body is not read and any POST matches, as before.
            new FixtureResponse("POST", "P/_apis/wiql", "any.json", null),
            // A path whose entries all name one: the most texts matched wins, and a body matching none is unmapped.
            new FixtureResponse("POST", "P/_apis/runs", "preview.json", null, Body: ["\"previewRun\":true"]),
            new FixtureResponse("POST", "P/_apis/runs", "refused.json", null, Body: ["\"previewRun\":true", "\"docs\":\"true\""]),
            new FixtureResponse("POST", "P/_apis/runs", "run.json", null, Body: ["\"templateParameters\":"]),
        ]);
        using var http = new HttpClient(handler);

        async Task<string> Post(string relative, string body) =>
            await (await http.PostAsync(new Uri(organization, relative), new StringContent(body))).Content.ReadAsStringAsync();

        await Assert.That(await Post("P/_apis/wiql", "{\"query\":\"anything\"}")).Contains("any");
        await Assert.That(await Post("P/_apis/wiql", "")).Contains("any");
        await Assert.That(await Post("P/_apis/runs", "{\"previewRun\":true,\"templateParameters\":{\"docs\":\"false\"}}")).Contains("preview");
        await Assert.That(await Post("P/_apis/runs", "{\"previewRun\":true,\"templateParameters\":{\"docs\":\"true\"}}")).Contains("refused");
        await Assert.That(await Post("P/_apis/runs", "{\"templateParameters\":{\"docs\":\"true\"}}")).Contains("run");
        await Assert.That(handler.Unmapped).IsEmpty();

        // Case counts, and a body none of the entries names is not handed to another entry.
        await Assert.That(await Post("P/_apis/runs", "{\"PreviewRun\":true}")).Contains("FixtureMissing");
        await Assert.That(await Post("P/_apis/runs", "{}")).Contains("FixtureMissing");
        await Assert.That(handler.Unmapped).IsEquivalentTo(["POST P/_apis/runs", "POST P/_apis/runs"]);
    }

    [Test]
    public async Task An_entry_with_a_host_answers_only_on_that_host_relative_to_the_organisation_name()
    {
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File("org.json"), "{ \"which\": \"org\" }");
        await File.WriteAllTextAsync(folder.File("vssps.json"), "{ \"which\": \"vssps\" }");
        var organization = new Uri("https://dev.azure.com/o/");
        using var handler = new FixtureHandler(folder.Path, organization,
        [
            new FixtureResponse(null, "_apis/graph/Subjects/aad.QQ/avatars", "org.json", null),
            new FixtureResponse(null, "_apis/graph/Subjects/aad.QQ/avatars", "vssps.json", null, Host: "vssps.dev.azure.com"),
        ], "o");
        using var http = new HttpClient(handler);

        async Task<string> Get(string url) => await (await http.GetAsync(new Uri(url))).Content.ReadAsStringAsync();

        await Assert.That(await Get("https://vssps.dev.azure.com/o/_apis/graph/Subjects/aad.QQ/avatars?size=large")).Contains("vssps");
        await Assert.That(await Get("https://dev.azure.com/o/_apis/graph/Subjects/aad.QQ/avatars")).Contains("org");
        await Assert.That(handler.Unmapped).IsEmpty();

        // Another host, another organisation on the host, or a person without an entry: unmapped, loudly.
        await Get("https://vssps.example.com/o/_apis/graph/Subjects/aad.QQ/avatars");
        await Get("https://vssps.dev.azure.com/p/_apis/graph/Subjects/aad.QQ/avatars");
        await Get("https://vssps.dev.azure.com/o/_apis/graph/Subjects/aad.Ug/avatars");
        await Assert.That(handler.Unmapped).IsEquivalentTo([
            "GET vssps.example.com/_apis/graph/Subjects/aad.QQ/avatars",
            "GET vssps.dev.azure.com/p/_apis/graph/Subjects/aad.QQ/avatars",
            "GET vssps.dev.azure.com/_apis/graph/Subjects/aad.Ug/avatars",
        ]);
    }

    [Test]
    public async Task The_default_fixtures_answer_every_call_of_the_pull_request_pages_and_their_writes()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = new DevOpsDeck.App.Features.PullRequests.PullRequestsViewModel(fixtures.Connection, test.Services);
        await page.WhenLoadedAsync();
        var rows = page.Panel.NeedsMyReview.Concat(page.Panel.CreatedByMe).Concat(page.Panel.Other).ToList();
        var pipeline = new DevOpsDeck.App.Shared.Actions.ActionPipeline();

        foreach (var pr in rows.Select(r => r.Snapshot!))
        {
            var action = pr.CreatedByMe
                ? DevOpsDeck.App.Features.PullRequests.SetAutoComplete.Create(fixtures.Connection, pr, DefaultFixtures.Me, DevOpsDeck.App.Shared.Settings.AutoCompleteDefaults.Default, null)
                : DevOpsDeck.App.Features.PullRequests.VotePullRequest.Create(fixtures.Connection, pr, DefaultFixtures.Me, DevOpsDeck.App.Features.PullRequests.PullRequestVote.Approve, null);
            var running = pipeline.RunAsync(action);
            pipeline.Confirm();
            await Assert.That(await running).IsEqualTo(DevOpsDeck.App.Shared.Actions.ActionOutcome.Sent);
        }

        await Assert.That(rows).Count().IsEqualTo(9);
        await Assert.That(page.Panel.Error).IsNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_folder_without_a_manifest_is_refused()
    {
        using var folder = new TempFolder();

        var ok = FixtureMode.TryLoad(folder.Path, out _, out var error);

        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains("manifest.json does not exist");
    }

    [Test]
    public async Task A_manifest_naming_a_missing_file_is_refused()
    {
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File("manifest.json"), """
            { "connection": { "organizationUrl": "https://dev.azure.com/o", "project": "P", "projectId": "5a3c1e00-0000-4000-8000-000000000101", "team": "T", "teamId": "5a3c1e00-0000-4000-8000-000000000201" },
              "responses": [ { "path": "_apis/projects", "file": "missing.json" } ] }
            """);

        var ok = FixtureMode.TryLoad(folder.Path, out _, out var error);

        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains("missing.json");
    }

    [Test]
    public async Task The_fixture_profile_is_the_example_and_its_sections_are_the_manifest_ones()
    {
        using var fixtures = Load();
        var example = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "profiles", "example.profile.json"));

        await Assert.That(fixtures.Manifest.Connection!.ProfileFile).IsEqualTo("team.profile.json");
        await Assert.That(fixtures.ProfileText).IsEqualTo(example);
        var reading = DevOpsDeck.App.Shared.Profiles.ProfileReader.Check(fixtures.ProfileText!, "team.profile.json");
        await Assert.That(reading.IsValid).IsTrue();
        static string Written(DevOpsDeck.App.Shared.Profiles.ConnectionProfile profile) => DevOpsDeck.App.Shared.Profiles.ProfileDocument.Write(
            DevOpsDeck.App.Shared.Profiles.ProfileDocument.FromConnection(profile, "https://dev.azure.com/fabrikam-sample", "Sample Project", "Sample Project Team"));
        await Assert.That(Written(reading.Profile!.ConnectionProfile)).IsEqualTo(Written(fixtures.Manifest.Connection.Profile));
    }

    [Test]
    public async Task Seeding_keeps_the_profile_text_or_with_no_profile_none()
    {
        using var fixtures = Load();
        var settings = new SettingsStore(fixtures.Paths.SettingsFile);
        var secrets = new InMemorySecretStore();

        fixtures.Seed(settings, secrets, ThemePreference.Dark);
        await Assert.That(settings.Current.Connection!.ProfileDocument).IsEqualTo(fixtures.ProfileText);
        await Assert.That(settings.Current.Connection.Profile.HasDeployments).IsTrue();

        fixtures.Seed(settings, secrets, ThemePreference.Dark, withProfile: false);
        await Assert.That(settings.Current.Connection!.ProfileDocument).IsNull();
        await Assert.That(settings.Current.Connection.Profile.HasDeployments).IsFalse();
    }

    private static FixtureMode Load()
    {
        if (!FixtureMode.TryLoad(DefaultFolder, out var fixtures, out var error))
        {
            throw new InvalidOperationException(error);
        }

        fixtures.Handler.HonoursDelays = false;
        return fixtures;
    }
}
