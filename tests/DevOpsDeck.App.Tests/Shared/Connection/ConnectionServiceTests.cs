using System.Net;
using System.Text.Json;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Shared.Connection;

public class ConnectionServiceTests
{
    private static readonly Guid _projectId = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000101");
    private static readonly Guid _teamId = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000202");

    [Test]
    public async Task Nothing_saved_means_not_connected()
    {
        using var test = new TestServices();

        await Assert.That(test.Services.Connection.LoadSaved()).IsFalse();
        await Assert.That(test.Services.Connection.State).IsEqualTo(ConnectionState.NotConnected);
        await Assert.That(test.Services.Connection.Error).IsNull();
    }

    [Test]
    public async Task A_saved_connection_loads_and_verifies()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test, signedInAs: "Old Name");

        await Assert.That(test.Services.Connection.LoadSaved()).IsTrue();
        await Assert.That(test.Services.Connection.SignedInAs).IsEqualTo("Old Name");
        await Assert.That(test.Services.Connection.State).IsEqualTo(ConnectionState.Checking);

        await test.Services.Connection.VerifyAsync();

        await Assert.That(test.Services.Connection.State).IsEqualTo(ConnectionState.Connected);
        await Assert.That(test.Services.Connection.SignedInAs).IsEqualTo("Test User");
        await Assert.That(test.Services.Settings.Current.Connection!.SignedInAs).IsEqualTo("Test User");
        var auth = test.Handler.Requests[0].Headers.Authorization!;
        await Assert.That(auth.Scheme).IsEqualTo("Basic");
    }

    [Test]
    public async Task A_missing_token_asks_to_connect_again()
    {
        using var test = new TestServices();
        SampleConnection.Seed(test, token: null);

        await Assert.That(test.Services.Connection.LoadSaved()).IsFalse();
        await Assert.That(test.Services.Connection.Error).Contains("Connect again");
    }

    [Test]
    public async Task A_rejected_token_fails_the_check_but_keeps_the_connection()
    {
        using var test = new TestServices(new RouteHandler().Status("_apis/connectionData", HttpStatusCode.Unauthorized));
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();

        await test.Services.Connection.VerifyAsync();

        await Assert.That(test.Services.Connection.State).IsEqualTo(ConnectionState.Failed);
        await Assert.That(test.Services.Connection.Error).Contains("did not accept the token");
        await Assert.That(test.Services.Connection.Primary).IsNotNull();
    }

    [Test]
    public async Task Disconnect_forgets_the_wiki_chosen_in_the_organisations_projects()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var other = new ChosenWikiSetting(new ProjectKey("https://dev.azure.com/other-org/", Guid.NewGuid()).ToString(), "w");
        test.Services.Settings.Update(s => s with { Wiki = new WikiPageSettings([other]).WithChosen(test.Services.Connection.Primary!.Key.ToString(), "own") });

        await test.Services.Connection.DisconnectAsync();

        await Assert.That(test.Services.Settings.Current.Wiki!.Chosen!).IsEquivalentTo([other]);
        await Assert.That(new WikiPageSettings([other]).Without("https://dev.azure.com/other-org/")).IsNull();
    }

    [Test]
    public async Task Disconnect_removes_token_settings_and_cache()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var key = test.Services.Connection.Primary!.CacheKey;
        await test.Snapshots.SetAsync(key, "items", new ItemList([]), test.Time.GetUtcNow(), SyncTestJsonContext.Default.ItemList);
        var changed = 0;
        test.Services.Connection.Changed += (_, _) => changed++;

        await test.Services.Connection.DisconnectAsync();

        await Assert.That(test.Secrets.Read("pat/sample-org")).IsNull();
        await Assert.That(test.Services.Settings.Current.Connection).IsNull();
        await Assert.That(await test.Snapshots.GetAsync(key, "items", SyncTestJsonContext.Default.ItemList)).IsNull();
        await Assert.That(test.Services.Connection.Primary).IsNull();
        await Assert.That(test.Services.Connection.State).IsEqualTo(ConnectionState.NotConnected);
        await Assert.That(changed).IsEqualTo(1);
    }

    [Test]
    public async Task Disconnect_deletes_every_snapshot_of_the_connection_and_none_of_another()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var key = test.Services.Connection.Primary!.CacheKey;
        const string other = "https://dev.azure.com/other-org/";
        var now = test.Time.GetUtcNow();
        foreach (var source in new[] { "sprints", "pull-requests", "pipelines" })
        {
            await test.Snapshots.SetAsync(key, source, new ItemList([]), now, SyncTestJsonContext.Default.ItemList);
        }

        await test.Snapshots.SetAsync(other, "sprints", new ItemList([new Item("a", "kept")]), now, SyncTestJsonContext.Default.ItemList);
        await test.Snapshots.SetAsync(other, "pipelines", new ItemList([]), now, SyncTestJsonContext.Default.ItemList);

        await test.Services.Connection.DisconnectAsync();

        await Assert.That(await test.Snapshots.CountAsync(key)).IsEqualTo(0);
        await Assert.That(await test.Snapshots.CountAsync(other)).IsEqualTo(2);
        var kept = await test.Snapshots.GetAsync(other, "sprints", SyncTestJsonContext.Default.ItemList);
        await Assert.That(kept!.Value.Items.Single().Title).IsEqualTo("kept");
    }

    [Test]
    public async Task Disconnect_stops_the_connections_sources_so_a_refresh_in_flight_writes_nothing_back()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var key = test.Services.Connection.Primary!.CacheKey;
        var fetchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SyncSourceOptions("items", TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));

        // A fetch that ignores cancellation: the worst case for a refresh in flight.
        using var source = test.Sync.Create(options, key, SyncTestJsonContext.Default.ItemList, async _ =>
        {
            fetchStarted.TrySetResult();
            await release.Task;
            return new ItemList([new Item("late", "written after the delete")]);
        });
        source.Start();
        await fetchStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var disconnecting = test.Services.Connection.DisconnectAsync();
        release.SetResult();
        await disconnecting.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(await test.Snapshots.CountAsync(key)).IsEqualTo(0);
        await Assert.That(source.Value).IsNull();
        await Assert.That(test.Sync.RunningCount).IsEqualTo(0);
    }

    [Test]
    public async Task Saving_another_organisation_stops_the_old_sources_and_deletes_only_their_snapshots()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var oldKey = test.Services.Connection.Primary!.CacheKey;
        const string unrelated = "https://dev.azure.com/unrelated-org/";
        var now = test.Time.GetUtcNow();
        await test.Snapshots.SetAsync(oldKey, "pull-requests", new ItemList([]), now, SyncTestJsonContext.Default.ItemList);
        await test.Snapshots.SetAsync(unrelated, "pull-requests", new ItemList([]), now, SyncTestJsonContext.Default.ItemList);
        var fetchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var source = test.Sync.Create(new SyncSourceOptions("items", TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)), oldKey,
            SyncTestJsonContext.Default.ItemList, async _ =>
            {
                fetchStarted.TrySetResult();
                await release.Task;
                return new ItemList([new Item("late", "written after the switch")]);
            });
        source.Start();
        await fetchStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var saving = test.Services.Connection.SaveAsync(AdoOrganization.Parse("https://dev.azure.com/other-org"), "other-token", "P", Guid.NewGuid(), "T", Guid.NewGuid(), "Someone");
        release.SetResult();
        await saving.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(await test.Snapshots.CountAsync(oldKey)).IsEqualTo(0);
        await Assert.That(await test.Snapshots.CountAsync(unrelated)).IsEqualTo(1);
        await Assert.That(test.Sync.RunningCount).IsEqualTo(0);
        await Assert.That(test.Services.Connection.Primary!.CacheKey).IsNotEqualTo(oldKey);
    }

    [Test]
    public async Task The_profiles_pull_request_defaults_are_saved_with_the_connection_and_loaded_again()
    {
        using var test = new TestServices(SampleJson.Organisation());
        var defaults = new PullRequestSettings(PullRequestMergeStrategy.Rebase);

        await test.Services.Connection.SaveAsync(
            AdoOrganization.Parse("https://dev.azure.com/sample-org"), SampleJson.Token, "Sample Project", _projectId, "Sample Team", _teamId, "Test User",
            profile: new ConnectionProfile(PullRequests: defaults));
        var json = JsonSerializer.Serialize(test.Services.Settings.Current, SettingsJsonContext.Default.AppSettings);
        test.Services.Settings.Save(JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings)!);

        await Assert.That(test.Services.Connection.Primary!.Profile.PullRequests).IsEqualTo(defaults);
        await Assert.That(json).Contains("\"defaultMergeStrategy\": \"rebase\"");
        await Assert.That(test.Services.Connection.LoadSaved()).IsTrue();
        await Assert.That(test.Services.Connection.Primary!.Profile.PullRequests).IsEqualTo(defaults);
    }

    [Test]
    public async Task Saving_the_same_organisation_keeps_its_snapshots()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var key = test.Services.Connection.Primary!.CacheKey;
        await test.Snapshots.SetAsync(key, "pull-requests", new ItemList([]), test.Time.GetUtcNow(), SyncTestJsonContext.Default.ItemList);

        await test.Services.Connection.SaveAsync(AdoOrganization.Parse("https://dev.azure.com/sample-org"), SampleJson.Token, "Sample Project", _projectId, "Other Team", Guid.NewGuid(), "Test User");

        await Assert.That(await test.Snapshots.CountAsync(key)).IsEqualTo(1);
        await Assert.That(test.Secrets.Read("pat/sample-org")).IsEqualTo(SampleJson.Token);
    }

    [Test]
    public async Task The_signed_in_user_id_is_saved_after_the_check_and_used_on_the_next_start()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();

        await test.Services.Connection.VerifyAsync();

        var expected = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001");
        await Assert.That(test.Services.Settings.Current.Connection!.UserId).IsEqualTo(expected);
        await Assert.That(test.Services.Connection.Primary!.UserId).IsEqualTo(expected);
        test.Services.Connection.LoadSaved();
        await Assert.That(await test.Services.Connection.Primary!.GetUserIdAsync()).IsEqualTo(expected);
    }

    [Test]
    public async Task The_signed_in_users_descriptor_is_saved_after_the_check_and_used_on_the_next_start()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        await Assert.That(test.Services.Connection.SignedInDescriptor).IsNull();

        await test.Services.Connection.VerifyAsync();

        await Assert.That(test.Services.Connection.SignedInDescriptor).IsEqualTo("aad.VGVzdC1Vc2Vy");
        await Assert.That(test.Services.Settings.Current.Connection!.UserDescriptor).IsEqualTo("aad.VGVzdC1Vc2Vy");
        test.Services.Connection.LoadSaved();
        await Assert.That(test.Services.Connection.Primary!.UserDescriptor).IsEqualTo("aad.VGVzdC1Vc2Vy");
        await Assert.That(test.Services.Connection.SignedInDescriptor).IsEqualTo("aad.VGVzdC1Vc2Vy");
    }

    [Test]
    public async Task Who_is_signed_in_is_read_once_for_the_connection()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;

        var first = await connection.GetSignedInUserAsync();
        var second = await connection.GetSignedInUserAsync();
        var id = await connection.GetUserIdAsync();

        await Assert.That(second).IsSameReferenceAs(first);
        await Assert.That(id).IsEqualTo(first.Id);
        await Assert.That(test.Handler.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/_apis/connectionData", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task Saving_another_organisation_removes_the_old_token()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();

        await test.Services.Connection.SaveAsync(AdoOrganization.Parse("https://dev.azure.com/other-org"), "other-token", "P", Guid.NewGuid(), "T", Guid.NewGuid(), "Someone");

        await Assert.That(test.Secrets.Read("pat/sample-org")).IsNull();
        await Assert.That(test.Secrets.Read("pat/other-org")).IsEqualTo("other-token");
    }

    [Test]
    public async Task The_old_token_is_removed_only_once_the_new_connection_is_in_use()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        var secrets = new WatchedSecrets(test.Secrets);
        var connection = Service(test, secrets);
        connection.LoadSaved();
        secrets.OnDelete = key => secrets.Seen.Add($"{key} while {connection.Primary!.Organization.Name} is in use");

        var left = await SaveOtherAsync(connection);

        await Assert.That(left).IsNull();
        await Assert.That(secrets.Seen).IsEquivalentTo(["pat/sample-org while other-org is in use"]);
    }

    [Test]
    public async Task A_save_that_fails_leaves_the_old_connection_with_its_token_and_lists_and_no_new_token()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var before = test.Services.Connection.Primary!;
        await test.Snapshots.SetAsync(before.CacheKey, "pull-requests", new ItemList([]), test.Time.GetUtcNow(), SyncTestJsonContext.Default.ItemList);
        File.Delete(test.Services.Paths.SettingsFile);
        Directory.CreateDirectory(test.Services.Paths.SettingsFile);

        await Assert.That(() => SaveOtherAsync(test.Services.Connection)).ThrowsException();

        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
        await Assert.That(test.Secrets.Read("pat/sample-org") == SampleJson.Token).IsTrue();
        await Assert.That(test.Secrets.Read("pat/other-org") is null).IsTrue();
        await Assert.That(await test.Snapshots.CountAsync(before.CacheKey)).IsEqualTo(1);
    }

    [Test]
    public async Task A_save_that_fails_says_why_also_when_the_new_token_cannot_be_removed()
    {
        using var test = new TestServices(SampleJson.Organisation());
        var connection = Service(test, new WatchedSecrets(test.Secrets) { OnDelete = _ => throw new SecretStoreException("locked") });
        File.Delete(test.Services.Paths.SettingsFile);
        Directory.CreateDirectory(test.Services.Paths.SettingsFile);

        var thrown = await Assert.That(() => SaveOtherAsync(connection)).ThrowsException();

        await Assert.That(thrown is IOException or UnauthorizedAccessException).IsTrue();
    }

    [Test]
    public async Task An_old_token_that_cannot_be_removed_is_said_and_the_new_connection_stays()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        var secrets = new WatchedSecrets(test.Secrets) { OnDelete = _ => throw new SecretStoreException("locked") };
        var connection = Service(test, secrets);
        connection.LoadSaved();
        var oldKey = connection.Primary!.CacheKey;
        await test.Snapshots.SetAsync(oldKey, "pull-requests", new ItemList([]), test.Time.GetUtcNow(), SyncTestJsonContext.Default.ItemList);

        var left = await SaveOtherAsync(connection);

        await Assert.That(left).StartsWith("You are connected to other-org, but this of sample-org could not be removed from this computer: its token");
        await Assert.That(connection.Primary!.Organization.Name).IsEqualTo("other-org");
        await Assert.That(await test.Snapshots.CountAsync(oldKey)).IsEqualTo(0);
    }

    private static ConnectionService Service(TestServices test, ISecretStore secrets) =>
        new(test.Services.Settings, secrets, test.Sync, new HttpClient(test.Handler, disposeHandler: false));

    private static Task<string?> SaveOtherAsync(ConnectionService connection) => connection.SaveAsync(
        AdoOrganization.Parse("https://dev.azure.com/other-org"), "other-token", "P", Guid.NewGuid(), "T", Guid.NewGuid(), "Someone");

    private sealed class WatchedSecrets(ISecretStore inner) : ISecretStore
    {
        public List<string> Seen { get; } = [];

        public Action<string>? OnDelete { get; set; }

        public string Description => inner.Description;

        public string? Read(string key) => inner.Read(key);

        public void Write(string key, string secret) => inner.Write(key, secret);

        public bool Delete(string key)
        {
            OnDelete?.Invoke(key);
            return inner.Delete(key);
        }
    }

    [Test]
    [Arguments(AdoErrorKind.SignInRequired, "expired")]
    [Arguments(AdoErrorKind.Unauthorized, "revoked")]
    [Arguments(AdoErrorKind.Forbidden, "scope")]
    [Arguments(AdoErrorKind.NotFound, "Check the URL")]
    [Arguments(AdoErrorKind.Network, "online")]
    [Arguments(AdoErrorKind.RateLimited, "Wait a minute")]
    [Arguments(AdoErrorKind.Server, "on its side")]
    [Arguments(AdoErrorKind.Unexpected, "did not expect: boom")]
    public async Task Every_error_kind_has_a_sentence(AdoErrorKind kind, string expected)
    {
        await Assert.That(ConnectionErrors.Describe(new AdoApiException(kind, "boom"))).Contains(expected);
    }
}
