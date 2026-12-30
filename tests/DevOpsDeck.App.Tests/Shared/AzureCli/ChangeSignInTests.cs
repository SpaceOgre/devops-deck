using System.Net;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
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
        await test.App.Connection.VerifyAsync();
        var asked = test.Cli.Asked.Count;
        await Assert.That(asked).IsEqualTo(1);
        var old = test.App.Connection.CliSignIn!;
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
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(asked);
        await test.App.Connection.TokenAccess.Started;

        // Long after its token has ended, requests go on with the access token, and the old sign-in asks nothing more.
        test.Services.Time.Advance(TimeSpan.FromHours(3));
        await test.App.Connection.VerifyAsync();
        await Assert.That(test.App.Connection.Error).IsNull();
        await Assert.That(async () => await old.GetAuthorizationAsync(default)).Throws<AdoSignInException>();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(asked);
    }

    [Test]
    [Arguments(SignInChange.ReplaceToken)]
    [Arguments(SignInChange.ToAzureCli)]
    [Arguments(SignInChange.ToToken)]
    public async Task A_change_that_cannot_be_saved_changes_nothing_and_can_be_tried_again(SignInChange change)
    {
        using var test = await Setup.CreateAsync(withCli: change == SignInChange.ToToken);
        var before = test.App.Connection.Primary;
        var token = test.Services.Secrets.Read(Key);
        var changing = test.App.ReplaceToken.AskAsync(change);
        var dialog = test.App.ReplaceToken.Current!;
        dialog.Token = dialog.UsesToken ? "new-token-1234567890" : string.Empty;

        // A folder where the settings file is written first.
        var blocked = Directory.CreateDirectory(test.App.Paths.SettingsFile + ".tmp");
        await dialog.CheckCommand.ExecuteAsync(null);

        await Assert.That(dialog.Error).StartsWith("The change could not be saved:").And.EndsWith("still in use.");
        await Assert.That(test.App.ReplaceToken.IsOpen && !dialog.IsChecking).IsTrue();
        await Assert.That(test.Services.Secrets.Read(Key)).IsEqualTo(token);
        await Assert.That(test.App.Connection.Primary).IsSameReferenceAs(before);

        blocked.Delete();
        await dialog.CheckCommand.ExecuteAsync(null);
        await Assert.That(await changing).IsTrue();
        await Assert.That(test.Services.Secrets.Read(Key)).IsEqualTo(change == SignInChange.ToAzureCli ? null : "new-token-1234567890");
        await Assert.That(test.App.Connection.CliSignIn is not null).IsEqualTo(change == SignInChange.ToAzureCli);
    }

    [Test]
    public async Task After_a_save_that_failed_the_dialog_can_be_closed()
    {
        using var test = await Setup.CreateAsync(withCli: false);
        var changing = test.App.ReplaceToken.AskAsync(SignInChange.ToAzureCli);
        var dialog = test.App.ReplaceToken.Current!;
        Directory.CreateDirectory(test.App.Paths.SettingsFile + ".tmp");
        await dialog.CheckCommand.ExecuteAsync(null);

        dialog.Cancel();

        await Assert.That(await changing).IsFalse();
        await Assert.That(test.App.ReplaceToken.IsOpen).IsFalse();
    }

    [Test]
    public async Task The_token_goes_only_after_the_new_way_is_saved_and_one_left_behind_goes_at_the_next_start()
    {
        using var test = await Setup.CreateAsync(withCli: false);
        List<string?> atSave = [];
        test.App.Settings.Changed += (_, s) => atSave.Add(s.Connection?.SignIn is null ? "token" : test.Services.Secrets.Read(Key));
        var changing = test.App.ReplaceToken.AskAsync(SignInChange.ToAzureCli);

        await test.App.ReplaceToken.Current!.CheckCommand.ExecuteAsync(null);
        await changing;

        await Assert.That(atSave[0]).IsEqualTo(SampleJson.Token);
        await Assert.That(test.Services.Secrets.Read(Key)).IsNull();

        // As if the app had ended between the two.
        test.Services.Secrets.Write(Key, SampleJson.Token);
        test.App.Connection.RemoveTokenLeftBehind();
        await Assert.That(test.Services.Secrets.Read(Key)).IsNull();
        await Assert.That(test.Services.ReadLog()).DoesNotContain(SampleJson.Token);
    }

    [Test]
    public async Task A_token_in_use_is_never_taken_for_one_left_behind()
    {
        using var test = await Setup.CreateAsync(withCli: false);

        test.App.Connection.RemoveTokenLeftBehind();

        await Assert.That(test.Services.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
    }

    [Test]
    public async Task A_later_check_takes_over_from_the_one_on_its_way()
    {
        using var test = await Setup.CreateAsync(withCli: false);
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        var closed = new TaskCompletionSource<AzureCliWindow>();
        test.Cli.WindowEnd = closed.Task;
        var changing = test.App.ReplaceToken.AskAsync(SignInChange.ToAzureCli);
        var dialog = test.App.ReplaceToken.Current!;
        await dialog.CheckCommand.ExecuteAsync(null);
        await Assert.That(dialog.StillInUseNote).IsEqualTo("Your access token is still in use.");
        var signingIn = dialog.Cli.SignInCommand.ExecuteAsync(null);

        // "Check again" while the window is open; it waits for its answer when the window closes.
        test.Cli.Answer = test.Token;
        test.Cli.Until = new TaskCompletionSource().Task;
        var first = dialog.CheckCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => test.Cli.Asked.Count == 2, "the first check asks");
        test.Cli.Until = Task.CompletedTask;
        closed.SetResult(AzureCliWindow.Closed);
        await signingIn;
        await first.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(await changing).IsTrue();
        await Assert.That(test.Cli.Ended).IsEqualTo(1);
        await Assert.That(test.App.Connection.CliSignIn).IsNotNull();
        await test.App.Connection.VerifyAsync();
        await Assert.That(test.App.Connection.Error).IsNull();
        await Assert.That(test.Services.ReadLog().Split("Change the sign-in:").Count(l => l.Contains("replaced", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task A_window_that_closes_never_answers_a_notice()
    {
        using var test = await Setup.CreateAsync(withCli: false, signedInAs: "Someone Else");
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        var changing = test.App.ReplaceToken.AskAsync(SignInChange.ToAzureCli);
        var dialog = test.App.ReplaceToken.Current!;
        await dialog.CheckCommand.ExecuteAsync(null);
        test.Cli.Answer = test.Token;

        await dialog.Cli.SignInCommand.ExecuteAsync(null);

        await Assert.That(dialog.Notice).IsNotNull();
        await Assert.That(changing.IsCompleted).IsFalse();
        await Assert.That(test.Services.Secrets.Read(Key)).IsEqualTo(SampleJson.Token);
        dialog.Cancel();
    }

    [Test]
    public async Task The_line_has_words_and_a_way_on_of_its_own()
    {
        using var test = await Setup.CreateAsync(withCli: true);
        using var line = test.Line();
        var asked = 0;
        line.SettingsAsked += (_, _) => asked++;
        await test.ExpireAsync();
        await Assert.That(line.OffersSettings).IsFalse();
        foreach (var window in (AzureCliWindow[])[AzureCliWindow.EndNotSeen, AzureCliWindow.NotOpened])
        {
            test.Cli.Window = () => window;
            await line.Way.SignInCommand.ExecuteAsync(null);
            await Assert.That(line.Way.Note).DoesNotContain("heck again").And.DoesNotContain("Run the command").And.Contains("ry again");
        }

        test.Cli.Answer = () => new AzureCliProblem.NoOrganization();
        await line.TryAgainCommand.ExecuteAsync(null);
        await Assert.That(line.OffersSettings).IsTrue();
        await Assert.That(line.Detail).DoesNotContain("URL");
        line.ChangeInSettingsCommand.Execute(null);
        await Assert.That(asked).IsEqualTo(1);
    }

    [Test]
    public async Task When_the_lists_were_read_is_not_said_of_another_connection()
    {
        using var test = await Setup.CreateAsync(withCli: true);
        using var line = test.Line();
        var list = test.App.Sync.Create(
            new SyncSourceOptions("pull-requests", TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)) { Area = AccessArea.PullRequests },
            test.App.Connection.Primary!.CacheKey,
            SyncTestJsonContext.Default.ItemList,
            _ => Task.FromResult(new ItemList([])));
        list.Start();
        await list.ParkedAsync(0);
        await test.ExpireAsync();
        await Assert.That(line.Detail).StartsWith("You see what was read at");

        test.Cli.Answer = test.Token;
        test.Azure.Json("_apis/connectionData", SampleJson.ConnectionData);
        await test.App.Connection.DisconnectAsync();
        SampleConnection.Seed(test.Services, token: null);
        test.App.Settings.Update(s => s with { Connection = s.Connection! with { SignIn = new SavedSignIn(AdoSignIn.AzureCli) } });
        test.App.Connection.LoadSaved();
        await test.App.Connection.VerifyAsync();
        await test.ExpireAsync();
        await Assert.That(line.Detail).StartsWith("You see what was read before");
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
