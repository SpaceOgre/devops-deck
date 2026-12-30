using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Shared.AzureCli;

/// <summary>A connection signed in with the Azure CLI: tried, saved, loaded, changed and ended, and where its token is.</summary>
public class AzureCliConnectionTests
{
    private const string CliToken = "eyJ0.cli-token.x";
    private const string TenantText = "0a1b2c3d-0000-4000-8000-0000000000aa";

    private static readonly Guid _tenant = Guid.Parse(TenantText);
    private static readonly AdoOrganization _organization = AdoOrganization.Parse("https://dev.azure.com/sample-org");

    [Test]
    public async Task Trying_it_asks_for_the_tenant_without_a_credential_and_shows_the_token_to_the_organisation_only()
    {
        using var test = new Setup();

        var tried = await test.Connection.AzureCli.TryAsync(_organization);

        using var credential = (AzureCliCredential)tried.Value!;
        await Assert.That(credential.Tenant).IsEqualTo(_tenant);
        await Assert.That(test.Cli.Asked).IsEquivalentTo([(Guid?)_tenant]);
        await Assert.That(test.Azure.Requests.Select(r => $"{r.Method} {r.Uri.AbsoluteUri.Split('?')[0]} {r.Token}")).IsEquivalentTo(
            ["HEAD https://dev.azure.com/sample-org/ ", $"GET https://dev.azure.com/sample-org/_apis/connectionData {CliToken}"]);
    }

    [Test]
    public async Task Trying_it_says_why_it_does_not_work()
    {
        using var test = new Setup();

        test.Azure.Tenant = Guid.Empty.ToString("D");
        await Assert.That((await test.Connection.AzureCli.TryAsync(_organization)).Value).IsEqualTo(new AzureCliProblem.NoTenant("sample-org"));
        await Assert.That(test.Cli.Asked).IsEmpty();

        test.Azure.Tenant = null;
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        await Assert.That((await test.Connection.AzureCli.TryAsync(_organization)).Value).IsEqualTo(new AzureCliProblem.NotSignedIn(null));
        await Assert.That(test.Cli.Asked).IsEquivalentTo([(Guid?)null]);

        test.Cli.Answer = test.Token;
        test.Azure.Accepted.Clear();
        await Assert.That((await test.Connection.AzureCli.TryAsync(_organization)).Value).IsEqualTo(new AzureCliProblem.NotLetIn("sample-org"));
    }

    [Test]
    public async Task A_saved_one_loads_without_the_secret_store_and_asks_only_when_a_request_is_made()
    {
        using var test = new Setup();
        test.SeedCli();

        await Assert.That(test.Connection.LoadSaved()).IsTrue();
        await Assert.That(test.Cli.Asked).IsEmpty();
        await Assert.That(test.Connection.Primary!.Http.SignIn).IsEqualTo(AdoSignIn.AzureCli);
        await Assert.That(test.Connection.HasSavedToken(_organization)).IsTrue();

        await test.Connection.VerifyAsync();

        await Assert.That(test.Connection.State).IsEqualTo(ConnectionState.Connected);
        await Assert.That(test.Cli.Asked).IsEquivalentTo([(Guid?)_tenant]);
        await Assert.That(test.Azure.Requests.Select(r => r.Token!).Distinct()).IsEquivalentTo([CliToken]);
    }

    [Test]
    public async Task Its_problem_is_the_connections_error_and_nothing_is_sent()
    {
        using var test = new Setup();
        test.SeedCli();
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        test.Connection.LoadSaved();

        await test.Connection.VerifyAsync();

        await Assert.That(test.Connection.State).IsEqualTo(ConnectionState.Failed);
        await Assert.That(test.Connection.Error).IsEqualTo("You are not signed in to the Azure CLI. Run az login --allow-no-subscriptions in a terminal, then try again.");
        await Assert.That(test.Azure.Requests).IsEmpty();
        await Assert.That(test.Connection.Primary).IsNotNull();
    }

    [Test]
    public async Task F5_and_a_write_ask_at_once_after_a_failure_and_a_poll_does_not()
    {
        using var test = new Setup();
        test.SeedCli();
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        test.Connection.LoadSaved();
        await test.Connection.VerifyAsync();
        await test.Connection.VerifyAsync();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);

        var shell = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(shell);
        var window = new MainWindowViewModel(shell.Registry, test.Services.Services);
        window.Refresh();
        await test.Connection.VerifyAsync();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(2);

        test.Services.Time.Advance(TimeSpan.FromSeconds(6));
        window.RefreshFocusedPane();
        await test.Connection.VerifyAsync();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(3);

        // What a button reads before its dialog is asked for at once too.
        test.Services.Time.Advance(TimeSpan.FromSeconds(6));
        var bound = new BoundActions<string>(test.Services.Services.Actions, () => "a pull request");
        bound.Add(new ActionDescriptor("sample", "Sample", "Sample", ""), null, async _ =>
        {
            await test.Connection.VerifyAsync();
            return null;
        });
        await Assert.That(bound.Start("sample")).IsTrue();
        await Wait.UntilAsync(() => test.Cli.Asked.Count == 4);

        test.Services.Time.Advance(TimeSpan.FromSeconds(6));
        test.Cli.Answer = test.Token;
        test.Services.Services.Actions.TrackWrite!("comment", null);
        await test.Connection.VerifyAsync();
        await Assert.That(test.Connection.State).IsEqualTo(ConnectionState.Connected);
    }

    [Test]
    public async Task What_the_connection_says_of_a_missing_address_names_no_token()
    {
        foreach (var isSent in (bool[])[true, false])
        {
            var error = new AdoApiException(AdoErrorKind.NotFound, new AzureCliProblem.NoOrganization().Text) { SignIn = AdoSignIn.AzureCli, NothingWasSent = !isSent };
            await Assert.That(ConnectionErrors.Describe(error)).Contains("that your account can see. " + (isSent ? "Check the URL." : "It may have been renamed or removed,")).And.DoesNotContain("token");
        }

        await Assert.That(ConnectionErrors.Describe(new AdoApiException(AdoErrorKind.NotFound, "x"))).Contains("that the token can see");
    }

    [Test]
    public async Task A_sign_in_an_older_version_left_out_is_asked_for_again_in_words_that_help()
    {
        using var test = new Setup();
        SampleConnection.Seed(test.Services, token: null);

        await Assert.That(test.Connection.LoadSaved()).IsFalse();
        await Assert.That(test.Connection.Error).IsEqualTo("No sign-in for sample-org is stored on this computer. Connect again and choose how to sign in.");
    }

    [Test]
    public async Task Services_without_an_azure_cli_start_none()
    {
        using var test = new TestServices();
        SampleConnection.Seed(test, token: null);
        test.Services.Settings.Update(s => s with { Connection = s.Connection! with { SignIn = new SavedSignIn(AdoSignIn.AzureCli) } });
        test.Services.Connection.LoadSaved();

        await test.Services.Connection.VerifyAsync();

        await Assert.That(test.Services.Connection.Error).StartsWith("The Azure CLI was not found on this computer.");
    }

    [Test]
    public async Task Changing_to_it_removes_the_access_token_and_leaves_its_own_nowhere()
    {
        using var test = new Setup();
        SampleConnection.Seed(test.Services);
        test.Connection.LoadSaved();
        var credential = await test.TryAsync();

        var left = await test.SaveAsync(azureCli: credential);
        await test.Connection.VerifyAsync();

        await Assert.That(left).IsNull();
        await Assert.That(test.Services.Secrets.Read("pat/sample-org")).IsNull();
        await Assert.That(test.Settings.Current.Connection!.SignIn).IsEqualTo(new SavedSignIn(AdoSignIn.AzureCli, _tenant));
        await Assert.That(test.Connection.CliSignIn).IsSameReferenceAs(credential);
        await Assert.That(test.Connection.ContainsSavedToken($"a {CliToken} b")).IsTrue();
        await Assert.That(test.Connection.ContainsSavedToken("a b")).IsFalse();

        test.Azure.Accepted.Clear();
        await Assert.That(() => test.Connection.Primary!.Core.GetConnectionDataAsync()).Throws<AdoApiException>();
        test.Services.ReadLog();
        test.Services.Snapshots.Dispose();
        foreach (var file in Directory.EnumerateFiles(test.Services.DataDirectory, "*", SearchOption.AllDirectories))
        {
            await Assert.That(await File.ReadAllTextAsync(file)).DoesNotContain(CliToken).Because(Path.GetFileName(file));
        }
    }

    [Test]
    public async Task Changing_to_an_access_token_ends_it()
    {
        using var test = await Setup.ConnectedAsync();
        var before = test.Connection.CliSignIn!;
        test.Azure.Accepted.Add(SampleJson.Token);

        await test.SaveAsync(SampleJson.Token);

        await Assert.That(test.Connection.CliSignIn).IsNull();
        await Assert.That(test.Settings.Current.Connection!.SignIn).IsNull();
        await Assert.That(test.Services.Secrets.Read("pat/sample-org")).IsEqualTo(SampleJson.Token);
        await Assert.That(() => before.GetAuthorizationAsync(default).AsTask()).Throws<AdoSignInException>();
        await test.Connection.VerifyAsync();
        await Assert.That(test.Azure.Requests[^1].Token).IsEqualTo(SampleJson.Token);
    }

    [Test]
    public async Task Another_team_or_a_profile_keeps_it_and_asks_nothing_new()
    {
        using var test = await Setup.ConnectedAsync();
        var credential = test.Connection.CliSignIn;
        var saved = test.Settings.Current.Connection!.SignIn;

        await test.SaveAsync(team: "Alpha Team");
        await Assert.That(test.Settings.Current.Connection!.SignIn).IsEqualTo(saved);
        test.Connection.ApplyProfile(test.Connection.Primary!.Key, ConnectionProfile.None, "{ }");
        test.Connection.AddProject(SavedProject.Create("Zeta Project", Guid.NewGuid(), "Zeta Team", Guid.NewGuid(), ProjectFollow.Everything, null, null));

        await Assert.That(test.Settings.Current.Connection!.SignIn).IsEqualTo(saved);
        await Assert.That(test.Connection.CliSignIn).IsSameReferenceAs(credential);
        await Assert.That(test.Connection.Projects.Select(p => p.Http).Distinct().Count()).IsEqualTo(1);
        await test.Connection.Primary!.Core.GetConnectionDataAsync();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);
    }

    [Test]
    public async Task The_organisations_other_address_keeps_the_way_and_another_organisation_does_not()
    {
        using var test = await Setup.ConnectedAsync();
        var first = test.Connection.CliSignIn!;

        await test.SaveAsync(organization: AdoOrganization.Parse("https://sample-org.visualstudio.com"));
        var second = test.Connection.CliSignIn!;
        await Assert.That(second).IsNotSameReferenceAs(first);
        await Assert.That(second.Tenant).IsEqualTo(_tenant);
        await Assert.That(() => first.GetAuthorizationAsync(default).AsTask()).Throws<AdoSignInException>();

        var other = AdoOrganization.Parse("https://dev.azure.com/other-org");
        await Assert.That(() => test.SaveAsync(organization: other)).Throws<SecretStoreException>();
        await Assert.That(test.Connection.CliSignIn).IsSameReferenceAs(second);
        await test.SaveAsync(SampleJson.Token, organization: other);
        await Assert.That(test.Connection.CliSignIn).IsNull();
        await Assert.That(test.Settings.Current.Connection!.SignIn).IsNull();
    }

    [Test]
    public async Task Disconnect_ends_it()
    {
        using var test = await Setup.ConnectedAsync();
        var credential = test.Connection.CliSignIn!;

        await test.Connection.DisconnectAsync();

        await Assert.That(test.Connection.CliSignIn).IsNull();
        await Assert.That(test.Settings.Current.Connection).IsNull();
        await Assert.That(credential.IsIn(CliToken)).IsFalse();
        await Assert.That(() => credential.GetAuthorizationAsync(default).AsTask()).Throws<AdoSignInException>();
    }

    [Test]
    public async Task No_scope_is_checked_and_no_write_kept()
    {
        using var test = await Setup.ConnectedAsync();
        var sent = test.Azure.Requests.Count;
        var access = test.Connection.TokenAccess;

        access.StartCheck();
        await access.Started;
        await Assert.That(await access.CheckAsync(test.Connection.Primary!, default)).IsNull();
        await Assert.That(access.LastCheck).IsNull();
        await Assert.That(access.Track(WriteScopes.Names.First())).IsNull();
        await Assert.That(test.Azure.Requests.Count).IsEqualTo(sent);
    }

    [Test]
    [Arguments("""{ "kind": "AzureCli", "tenant": "0a1b2c3d-0000-4000-8000-0000000000aa" }""", true)]
    [Arguments("""{ "kind": "AzureCli" }""", true)]
    [Arguments("""{ "kind": "Browser" }""", false)]
    [Arguments("""{ "kind": 7 }""", false)]
    [Arguments("""{ "kind": "AzureCli", "tenant": "& calc" }""", false)]
    [Arguments("5", false)]
    [Arguments("null", false)]
    public async Task A_way_this_version_does_not_know_costs_only_itself(string signIn, bool isCli)
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        await File.WriteAllTextAsync(path, $$"""
            { "listPaneWidth": 410, "connection": { "organizationUrl": "https://dev.azure.com/sample-org/", "project": "P", "projectId": "{{SampleConnection.ProjectId}}",
              "team": "T", "teamId": "{{SampleConnection.TeamId}}", "signedInAs": null, "signIn": {{signIn}} } }
            """);

        var store = new SettingsStore(path);

        await Assert.That(store.LoadError).IsNull();
        await Assert.That(store.Current.ListPaneWidth).IsEqualTo(410);
        await Assert.That(store.Current.Connection!.Project).IsEqualTo("P");
        await Assert.That(store.Current.Connection.SignIn?.Kind == AdoSignIn.AzureCli).IsEqualTo(isCli);
        store.Update(s => s with { ListPaneWidth = 420 });
        await Assert.That((await File.ReadAllTextAsync(path)).Contains("signIn\"", StringComparison.Ordinal)).IsEqualTo(isCli);
        await Assert.That(new SettingsStore(path).Current.Connection!.SignIn).IsEqualTo(store.Current.Connection.SignIn);
    }

    // Services with an invented Azure CLI and an organisation that lets its token in.
    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            Azure = new TokenOrganisation(CliToken) { Tenant = TenantText };
            Cli = new FakeAzureCli(Token);
            Services = TestServices.WithCli(Azure, Cli);
        }

        public TokenOrganisation Azure { get; }

        public FakeAzureCli Cli { get; }

        public TestServices Services { get; }

        public ConnectionService Connection => Services.Services.Connection;

        public SettingsStore Settings => Services.Services.Settings;

        public static async Task<Setup> ConnectedAsync()
        {
            var test = new Setup();
            await test.SaveAsync(azureCli: await test.TryAsync());
            return test;
        }

        public AzureCliAnswer Token() => new AzureCliToken(CliToken, Services.Time.GetUtcNow().AddHours(1));

        public void SeedCli()
        {
            SampleConnection.Seed(Services, token: null);
            Settings.Update(s => s with { Connection = s.Connection! with { SignIn = new SavedSignIn(AdoSignIn.AzureCli, _tenant) } });
        }

        public async Task<AzureCliCredential> TryAsync() => (AzureCliCredential)(await Connection.AzureCli.TryAsync(_organization)).Value!;

        public Task<string?> SaveAsync(string? token = null, AzureCliCredential? azureCli = null, string team = "Sample Project Team", AdoOrganization? organization = null) =>
            Connection.SaveAsync(
                organization ?? _organization, token, "Sample Project", SampleConnection.ProjectId, team, SampleConnection.TeamId, "Test User",
                Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001"), azureCli: azureCli);

        public void Dispose()
        {
            Connection.CliSignIn?.Dispose();
            Services.Dispose();
        }
    }
}
