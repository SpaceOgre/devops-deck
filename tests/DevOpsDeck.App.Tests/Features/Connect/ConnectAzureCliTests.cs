using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Features.Connect;

/// <summary>Connect's second step with the Azure CLI in place of a token: asked on Check it, repaired by signing in, saved by the last button.</summary>
public class ConnectAzureCliTests
{
    private const string Address = "https://dev.azure.com/sample-org";

    private static readonly Guid _tenant = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Test]
    public async Task The_token_is_the_first_choice_and_nothing_is_asked_before_check_it()
    {
        using var test = new Setup();
        using var connect = test.AtSecondStep();
        await Assert.That(connect.StepTitle).IsEqualTo("How to sign in");
        await Assert.That(connect.SignIn.IsToken).IsTrue();
        await Assert.That(connect.CheckTokenCommand.CanExecute(null)).IsFalse();

        connect.SignIn.UseAzureCli();

        await Assert.That(connect.CheckTokenCommand.CanExecute(null)).IsTrue();
        await Assert.That(connect.SignIn.Cli.Intro).Contains("It is for sample-org.");
        await Assert.That(connect.SignIn.Cli.CheckText).IsEqualTo("Check it");
        await Assert.That(test.Cli.Asked).IsEmpty();
        await Assert.That(test.Azure.Requests).IsEmpty();
    }

    [Test]
    public async Task It_connects_without_a_token_or_a_look_at_scopes()
    {
        using var test = new Setup();
        using var connect = test.AtSecondStep();
        connect.SignIn.UseAzureCli();

        await connect.CheckTokenAsync();
        connect.SelectedProject = connect.ProjectChoices.All.Single(p => p.Name == "Sample Project");
        await connect.WhenLoadedAsync();

        await Assert.That($"{connect.SignedInAs} {connect.WithAzureCli}").IsEqualTo("Test User with the Azure CLI");
        await Assert.That(connect.Access.Missing is null && connect.Access.Note is null && !connect.Access.IsChecking).IsTrue();

        await connect.SaveAsync();

        var connection = test.Services.Services.Connection;
        await Assert.That(connection.Primary!.Http.SignIn).IsEqualTo(AdoSignIn.AzureCli);
        await Assert.That(test.Services.Secrets.Read("pat/sample-org")).IsNull();

        // The page is gone, and the sign-in it checked is the connection's now.
        connect.Dispose();
        await connection.VerifyAsync();
        await Assert.That(connection.Error).IsNull();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Signing_in_opens_a_window_and_checks_again_when_it_has_closed()
    {
        using var test = new Setup();
        test.Cli.Answer = () => new AzureCliProblem.OtherCompany("sample-org", _tenant);
        using var connect = test.AtSecondStep();
        connect.SignIn.UseAzureCli();
        await connect.CheckTokenAsync();
        var way = connect.SignIn.Cli;
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.Error).IsNull();
        await Assert.That(way.Command).IsEqualTo("az login --allow-no-subscriptions --tenant 11111111-2222-3333-4444-555555555555");
        await Assert.That(way.CheckText).IsEqualTo("Check again");
        await Assert.That(test.Cli.Opened).IsEmpty();

        test.Cli.Answer = test.Token;
        await way.SignInCommand.ExecuteAsync(null);

        await Assert.That(test.Cli.Opened).IsEquivalentTo([new AzureCliLogin(_tenant)]);
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Project);
        await Assert.That(way.IsWaiting).IsFalse();
    }

    [Test]
    public async Task What_is_wrong_stays_until_there_is_an_answer_and_a_pasted_token_is_forgotten_by_the_check()
    {
        using var test = new Setup();
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        using var connect = test.AtSecondStep();
        connect.Token = SampleJson.Token;
        connect.SignIn.UseAzureCli();
        await Assert.That(connect.Token).IsEqualTo(SampleJson.Token);
        await connect.CheckTokenAsync();
        await Assert.That(connect.Token).IsEmpty();

        var hold = new TaskCompletionSource();
        test.Cli.Until = hold.Task;
        test.Cli.Answer = test.Token;
        var again = connect.CheckTokenAsync();
        await Wait.UntilAsync(() => test.Cli.Asked.Count == 2, "it is asked again");
        await Assert.That(connect.IsCheckingToken && connect.SignIn.Cli.HasProblem && connect.SignIn.Cli.CanSignIn).IsTrue();

        hold.SetResult();
        await again;
        await Assert.That(connect.SignIn.Cli.HasProblem).IsFalse();
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Project);
    }

    [Test]
    public async Task No_such_organisation_is_the_first_steps()
    {
        using var test = new Setup();
        test.Cli.Answer = () => new AzureCliProblem.NoOrganization();
        using var connect = test.AtSecondStep();
        connect.SignIn.UseAzureCli();

        await connect.CheckTokenAsync();

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Organisation);
        await Assert.That(connect.Error).Contains("Check the URL.");
    }

    [Test]
    [Arguments("token")]
    [Arguments("back")]
    [Arguments("dispose")]
    public async Task Leaving_the_way_stops_the_wait_and_the_question(string how)
    {
        using var test = new Setup();
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        test.Cli.Window = () => null;
        using var connect = test.AtSecondStep();
        connect.SignIn.UseAzureCli();
        await connect.CheckTokenAsync();
        var signingIn = connect.SignIn.Cli.SignInCommand.ExecuteAsync(null);
        await Assert.That(connect.SignIn.Cli.IsWaiting).IsTrue();

        Leave();
        await signingIn;
        await Assert.That(connect.SignIn.Cli.IsWaiting).IsFalse();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);

        void Leave()
        {
            switch (how)
            {
                case "token":
                    connect.SignIn.UseToken();
                    break;
                case "back":
                    connect.Previous();
                    break;
                default:
                    connect.Dispose();
                    break;
            }
        }
    }

    [Test]
    public async Task Going_back_to_a_token_after_the_check_does_not_save_the_azure_cli()
    {
        using var test = new Setup();
        using var connect = test.AtSecondStep();
        connect.SignIn.UseAzureCli();
        await connect.CheckTokenAsync();

        connect.Previous();
        connect.SignIn.UseToken();
        await Assert.That(connect.CheckTokenCommand.CanExecute(null)).IsFalse();
        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        connect.SelectedProject = connect.ProjectChoices.All.Single(p => p.Name == "Sample Project");
        await connect.WhenLoadedAsync();
        await connect.SaveAsync();

        await Assert.That(connect.WithAzureCli).IsEmpty();
        await Assert.That(test.Services.Services.Connection.Primary!.Http.SignIn).IsEqualTo(AdoSignIn.AccessToken);
    }

    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            Azure = SampleJson.Organisation();
            Cli = new FakeAzureCli(() => Token());
            Services = TestServices.WithCli(Azure, Cli);
        }

        public RouteHandler Azure { get; }

        public FakeAzureCli Cli { get; }

        public TestServices Services { get; }

        public AzureCliAnswer Token() => new AzureCliToken("eyJ0.cli-token.x", Services.Time.GetUtcNow().AddHours(1));

        public ConnectViewModel AtSecondStep()
        {
            var connect = new ConnectViewModel(Services.Services, new RecordingNavigator()) { Address = Address };
            connect.Next();
            return connect;
        }

        public void Dispose() => Services.Dispose();
    }
}
