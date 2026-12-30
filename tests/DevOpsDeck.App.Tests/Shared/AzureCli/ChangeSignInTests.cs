using System.Net;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Shared.AzureCli;

/// <summary>
/// From an access token to the Azure CLI and back in Settings, and the line at the top of the window while the Azure CLI's
/// sign-in does not work.
/// </summary>
public class ChangeSignInTests
{
    private const string Key = "pat/sample-org";

    [Test]
    public async Task To_the_azure_cli_the_token_goes_once_it_has_worked_and_the_rest_stays()
    {
        using var test = await Setup.CreateAsync(withCli: false);
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        using var page = test.Page();
        await Assert.That(page.HasToken && !page.HasAzureCli).IsTrue();
        await Assert.That(page.SignInNote).IsEqualTo("Access token, as Test User");
        var changing = page.ChangeSignInAsync();
        var dialog = test.App.ReplaceToken.Current!;
        await Assert.That(dialog.Consequence).Contains("Once it has worked, your access token is removed from").And.Contains("drafts stay");
        await Assert.That(test.Cli.Asked).IsEmpty();

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Cli.HasProblem && dialog.PrimaryText == "Check again").IsTrue();
        await Assert.That(test.Services.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);

        test.Cli.Answer = test.Token;
        await dialog.Cli.SignInCommand.ExecuteAsync(null);
        await changing;

        await Assert.That(test.Services.Secrets.Read(Key)).IsNull();
        await Assert.That(test.App.Connection.CliSignIn).IsNotNull();
        await Assert.That(test.App.Connection.Primary!.Team).IsEqualTo("Sample Project Team");
        await Assert.That(await test.HasListsAsync()).IsTrue();
        await Assert.That(test.App.Actions.LastResult!.Message).IsEqualTo("The app now uses the Azure CLI, and the access token is removed.");
        await Assert.That(page.HasAzureCli && !page.HasToken).IsTrue();
        await Assert.That(page.SignInNote).IsEqualTo("Azure CLI, as Test User");
        await Assert.That(page.DisconnectNote).DoesNotContain("token");

        // What it checked is the connection's now, and closing the dialog did not end it.
        await test.App.Connection.VerifyAsync();
        await Assert.That(test.App.Connection.Error).IsNull();
        await Assert.That(test.Services.ReadLog()).DoesNotContain(Setup.CliToken).And.DoesNotContain(SampleJson.Token);
    }

    [Test]
    public async Task To_a_token_the_azure_cli_is_no_longer_asked()
    {
        using var test = await Setup.CreateAsync(withCli: true);
        using var page = test.Page();
        var changing = page.ChangeSignInAsync();
        var dialog = test.App.ReplaceToken.Current!;
        await Assert.That(dialog.UsesToken).IsTrue();
        await Assert.That(dialog.CheckCommand.CanExecute(null)).IsFalse();
        dialog.Token = "new-token-1234567890";

        await dialog.CheckCommand.ExecuteAsync(null);
        await changing;

        await Assert.That(test.App.Connection.CliSignIn).IsNull();
        await Assert.That(test.Services.Secrets.Read(Key)).IsEqualTo("new-token-1234567890");
        await Assert.That(test.App.Settings.Current.Connection!.SignIn).IsNull();
        await Assert.That(await test.HasListsAsync()).IsTrue();
        await Assert.That(test.Cli.Asked).IsEmpty();
        await test.App.Connection.TokenAccess.Started;
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Another_person_in_the_azure_cli_needs_a_second_press(bool goesOn)
    {
        using var test = await Setup.CreateAsync(withCli: false, signedInAs: "Someone Else");
        var changing = test.App.ReplaceToken.AskAsync(SignInChange.ToAzureCli);
        var dialog = test.App.ReplaceToken.Current!;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Notice).StartsWith("The Azure CLI is signed in as Test User, and you are signed in as Someone Else.");
        await Assert.That(dialog.PrimaryText).IsEqualTo("Change it anyway");
        await Assert.That(test.Services.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        if (goesOn)
        {
            await dialog.CheckCommand.ExecuteAsync(null);
        }
        else
        {
            dialog.Cancel();
        }

        await Assert.That(await changing).IsEqualTo(goesOn);
        await Assert.That(test.App.Connection.CliSignIn is not null).IsEqualTo(goesOn);
        await Assert.That(test.Services.Secrets.Read(Key) is null).IsEqualTo(goesOn);
        await Assert.That(await test.HasListsAsync()).IsEqualTo(!goesOn);
    }

    [Test]
    public async Task An_account_that_cannot_see_the_project_changes_nothing()
    {
        using var test = await Setup.CreateAsync(withCli: false);
        test.Azure.Json("_apis/projects", """{ "count": 0, "value": [] }""");
        _ = test.App.ReplaceToken.AskAsync(SignInChange.ToAzureCli);
        var dialog = test.App.ReplaceToken.Current!;

        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Error).IsEqualTo("Your account in the Azure CLI cannot see Sample Project. Your access token is still in use.");
        await Assert.That(test.Services.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        dialog.Cancel();
    }

    [Test]
    public async Task The_line_shows_while_the_sign_in_does_not_work_and_goes_when_it_does()
    {
        using var test = await Setup.CreateAsync(withCli: true, isLoaded: false);

        // As the window does: made before the saved connection is loaded.
        using var line = test.Line();
        test.App.Connection.LoadSaved();
        var repaired = 0;
        line.Repaired += (_, _) => repaired++;
        await test.App.Connection.VerifyAsync();
        await Assert.That(line.Shown).IsNull();

        await test.ExpireAsync();

        await Assert.That(line.Shown).IsSameReferenceAs(line);
        await Assert.That(line.Way.Problem!.Message).IsEqualTo("Your Azure CLI sign-in has expired.");
        await Assert.That(line.Detail).StartsWith("You see what was read");
        await Assert.That(line.Way.Command).StartsWith("az login --allow-no-subscriptions");

        // Still not: the press is answered.
        test.Services.Time.Advance(TimeSpan.FromMinutes(1));
        await line.TryAgainCommand.ExecuteAsync(null);
        await Assert.That(line.Tried).EndsWith("it does not work yet.");
        await Assert.That(repaired).IsEqualTo(0);

        test.Azure.Json("_apis/connectionData", SampleJson.ConnectionData);
        test.Cli.Answer = test.Token;
        await line.Way.SignInCommand.ExecuteAsync(null);

        await Assert.That(line.Shown).IsNull();
        await Assert.That(repaired).IsEqualTo(1);
        await Assert.That(test.Cli.Opened.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Without_a_network_there_is_no_line_and_another_way_takes_it_away()
    {
        using var test = await Setup.CreateAsync(withCli: true);
        using var line = test.Line();
        test.Cli.Answer = () => new AzureCliProblem.NotAsked(DevOpsDeck.AzureDevOps.AdoErrorKind.Network);
        await test.App.Connection.VerifyAsync();
        await Assert.That(line.Shown).IsNull();

        test.Cli.Answer = () => new AzureCliProblem.NotInstalled();
        await line.TryAgainCommand.ExecuteAsync(null);
        await Assert.That(line.Shown is not null && line.Way.ShowsInstall).IsTrue();

        await test.App.Connection.DisconnectAsync();
        await Assert.That(line.Shown).IsNull();
    }

    private sealed class Setup : IDisposable
    {
        public const string CliToken = "eyJ0.cli-token.x";

        private Setup()
        {
            Azure = SampleJson.Organisation();
            Cli = new FakeAzureCli(() => Token());
            Services = TestServices.WithCli(Azure, Cli);
        }

        public RouteHandler Azure { get; }

        public FakeAzureCli Cli { get; }

        public TestServices Services { get; }

        public AppServices App => Services.Services;

        public static async Task<Setup> CreateAsync(bool withCli, string signedInAs = "Test User", bool isLoaded = true)
        {
            var test = new Setup();
            SampleConnection.Seed(test.Services, token: withCli ? null : SampleJson.Token, signedInAs: signedInAs);
            if (withCli)
            {
                test.App.Settings.Update(s => s with { Connection = s.Connection! with { SignIn = new SavedSignIn(AdoSignIn.AzureCli) } });
            }

            if (!isLoaded)
            {
                return test;
            }

            test.App.Connection.LoadSaved();
            await test.Services.Snapshots.SetAsync(
                test.App.Connection.Primary!.CacheKey, "pull-requests", new ItemList([]), test.Services.Time.GetUtcNow(), SyncTestJsonContext.Default.ItemList);
            return test;
        }

        public AzureCliAnswer Token() => new AzureCliToken(CliToken, Services.Time.GetUtcNow().AddHours(1));

        // The token's time is over, and the Azure CLI has no new one to give.
        public async Task ExpireAsync()
        {
            Cli.Answer = () => new AzureCliProblem.Expired(null);
            Services.Time.Advance(TimeSpan.FromHours(2));
            await App.Connection.VerifyAsync();
        }

        public ConnectionSettingsViewModel Page() => new(App, new RecordingNavigator());

        public SignInLine Line() => new(App.Connection, App.Sync, App.Actions, App.Launcher.OpenAsync);

        public async Task<bool> HasListsAsync() =>
            await Services.Snapshots.GetAsync(App.Connection.Primary!.CacheKey, "pull-requests", SyncTestJsonContext.Default.ItemList) is not null;

        public void Dispose()
        {
            App.Connection.CliSignIn?.Dispose();
            Services.Dispose();
        }
    }
}
