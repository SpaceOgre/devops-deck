using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.AzureCli;

/// <summary>What is shown of signing in with the Azure CLI, for every outcome, and what its buttons do.</summary>
public class AzureCliWayTests
{
    private static readonly Guid _tenant = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Test]
    public async Task Signing_in_is_offered_where_it_helps_and_installing_where_it_is_missing()
    {
        using var test = new Setup();
        AzureCliProblem[] signInHelps =
        [
            new AzureCliProblem.NotSignedIn(null), new AzureCliProblem.OtherCompany("sample-org", _tenant),
            new AzureCliProblem.Expired(_tenant), new AzureCliProblem.AnotherPerson("sample-org", _tenant),
        ];
        AzureCliProblem[] doesNot =
        [
            new AzureCliProblem.NotLetIn("sample-org"), new AzureCliProblem.NoLongerLetIn("sample-org"), new AzureCliProblem.OtherError(50196), new AzureCliProblem.NoOrganization(),
            new AzureCliProblem.TookTooLong(), new AzureCliProblem.NotUnderstood(), new AzureCliProblem.NoTenant("sample-org"),
            new AzureCliProblem.NotAsked(DevOpsDeck.AzureDevOps.AdoErrorKind.Network),
        ];
        foreach (var problem in signInHelps)
        {
            test.Way.Show(problem);
            await Assert.That(test.Way.SignInCommand.CanExecute(null) && test.Way.Command!.StartsWith("az login --allow-no-subscriptions", StringComparison.Ordinal)).IsTrue();
            await Assert.That(test.Way.ShowsInstall).IsFalse();
        }

        foreach (var problem in doesNot)
        {
            test.Way.Show(problem);
            await Assert.That(test.Way.SignInCommand.CanExecute(null) || test.Way.CanSignIn || test.Way.ShowsInstall).IsFalse();
            await Assert.That(problem.Message.Length > 0 && problem.Advice.Length > 0).IsTrue();
        }

        test.Way.Show(new AzureCliProblem.NotInstalled());
        await Assert.That(test.Way.ShowsInstall && !test.Way.CanSignIn).IsTrue();
        await test.Way.HowToInstallCommand.ExecuteAsync(null);
        await Assert.That(test.Services.Launcher.Opened.Single()).IsEqualTo(AzureCliWay.InstallPage);
    }

    [Test]
    public async Task Cancel_stops_only_the_wait()
    {
        using var test = new Setup();
        test.Cli.Window = () => null;
        test.Way.Show(new AzureCliProblem.NotSignedIn(null));
        var signingIn = test.Way.SignInCommand.ExecuteAsync(null);
        await Assert.That(test.Way.IsWaiting).IsTrue();

        test.Way.StopWaiting();
        await signingIn;

        await Assert.That(test.Way.IsWaiting).IsFalse();
        await Assert.That(test.Checks).IsEqualTo(0);
        await Assert.That(test.Way.SignInCommand.CanExecute(null)).IsTrue();
    }

    [Test]
    [Arguments(AzureCliWindow.Closed, 1, null)]
    [Arguments(AzureCliWindow.EndNotSeen, 0, "Check again when you have signed in")]
    [Arguments(AzureCliWindow.NotOpened, 0, "No window could be opened. Run the command")]
    public async Task After_the_window_it_is_checked_again_or_the_person_is_told_to(AzureCliWindow window, int checks, string? note)
    {
        using var test = new Setup();
        test.Cli.Window = () => window;
        test.Way.Show(new AzureCliProblem.NotSignedIn(null));

        await test.Way.SignInCommand.ExecuteAsync(null);

        await Assert.That(test.Checks).IsEqualTo(checks);
        await Assert.That(note is null ? test.Way.Note is null : test.Way.Note!.StartsWith(note, StringComparison.Ordinal)).IsTrue();
        await Assert.That(test.Way.IsWaiting).IsFalse();
    }

    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            Cli = new FakeAzureCli(() => new AzureCliProblem.NotSignedIn(null));
            Services = TestServices.WithCli(new RouteHandler(), Cli);
            var services = Services.Services;
            Way = new AzureCliWay(services.Connection.AzureCli, services.Actions, services.Launcher.OpenAsync, () =>
            {
                Checks++;
                return Task.CompletedTask;
            });
        }

        public int Checks { get; private set; }

        public FakeAzureCli Cli { get; }

        public TestServices Services { get; }

        public AzureCliWay Way { get; }

        public void Dispose()
        {
            Way.Dispose();
            Services.Dispose();
        }
    }
}
