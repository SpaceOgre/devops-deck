using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shell.Fixtures;

/// <summary>Fixture mode's invented Azure CLI: it signs in, and is in every state a screen has words for.</summary>
public class FixtureAzureCliTests
{
    [Test]
    public async Task The_set_with_the_azure_cli_connects_without_a_stored_secret()
    {
        using var azure = new DefaultFixtures(azureCli: true);
        using var test = azure.Services();
        test.Services.Connection.LoadSaved();

        await test.Services.Connection.VerifyAsync();

        await Assert.That(test.Services.Connection.State).IsEqualTo(ConnectionState.Connected);
        await Assert.That(test.Services.Connection.SignedInAs).IsEqualTo("Alex Example");
        await Assert.That(test.Secrets.Read("pat/fabrikam-sample")).IsNull();
        await Assert.That(test.Services.Connection.CliSignIn!.Problem).IsNull();
    }

    [Test]
    public async Task Every_state_shows_its_problem_and_works_again()
    {
        using var azure = new DefaultFixtures(azureCli: true);
        using var test = azure.Services();
        test.Services.Connection.LoadSaved();
        await test.Services.Connection.VerifyAsync();
        var cli = test.Services.InventedAzureCli!;
        foreach (var (state, problem) in FixtureAzureCli.States)
        {
            await Assert.That(cli.Start("azure-cli:" + state, test.Services)).IsTrue().Because(state);
            await cli.Started;
            var shown = test.Services.Connection.CliSignIn!.Problem;
            var expected = problem("fabrikam-sample");

            // What worked before and now asks to sign in has expired.
            await Assert.That(shown?.GetType()).IsEqualTo(expected is AzureCliProblem.NotSignedIn ? typeof(AzureCliProblem.Expired) : expected.GetType()).Because(state);

            cli.Start("azure-cli:works", test.Services);
            await cli.Started;
            await Assert.That(test.Services.Connection.CliSignIn!.Problem).IsNull().Because(state);
        }

        await Assert.That(cli.Start("azure-cli:no-such-state", test.Services)).IsFalse();
        await Assert.That(cli.Start("refresh", test.Services)).IsNull();
    }

    [Test]
    public async Task Its_actions_are_for_fixture_mode_only()
    {
        foreach (var name in (string[])["azure-cli:expired", " Azure-CLI:sign-in", "azure-cli:check", "connect:way:azure-cli"])
        {
            await Assert.That(AppArguments.RefusedAction(name, fixtureMode: false)).IsNotNull().Because(name);
            await Assert.That(AppArguments.RefusedAction(name, fixtureMode: true)).IsNull().Because(name);
        }
    }
}
