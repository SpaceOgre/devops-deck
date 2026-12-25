using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Connection;

public sealed class ConnectFlowTests
{
    private const string Token = "an-invented-token-for-this-test";

    [Test]
    public async Task Three_steps_end_in_the_app()
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Address);
        await Assert.That(phone.App.CanGoBack).IsFalse();

        flow.UseAddress(InventedApp.Address);
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(flow.TokenPage).IsEqualTo(new Uri("https://dev.azure.com/fabrikam-sample/_usersSettings/tokens"));
        await Assert.That(phone.Invented.Requests).IsEmpty();

        await flow.CheckAsync($"  {Token}\n");
        Console.WriteLine(string.Join('\n', phone.Invented.Requests));
        await Assert.That(phone.Invented.Unanswered).IsEmpty();
        await Assert.That(phone.Invented.Requests.Count).IsEqualTo(11);
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Ready);
        await Assert.That(flow.Report!.UserName).IsEqualTo("Alex Example");
        await Assert.That(flow.Report.Parts).IsEquivalentTo([
            new TokenPart("Pull requests and code", PartState.Works),
            new TokenPart("Work items and sprints", PartState.Works),
            new TokenPart("Pipelines and approvals", PartState.Works),
            new TokenPart("Failed tests of a run", PartState.Without, "Not in this token: they are not shown. Test Management: Read adds them."),
            new TokenPart("Wiki", PartState.Works),
            new TokenPart("Pictures", PartState.Works)]);

        // Which project is the person's to say.
        await Assert.That(flow.Report.Project).IsNull();
        await Assert.That(flow.CanFinish).IsFalse();
        await flow.ChooseAsync(flow.Report.Projects.Single(p => p.Name == "Sample Project"));
        await Assert.That(flow.CanFinish).IsTrue();
        flow.ChooseTeam(flow.Report.Teams.Single(t => t.Name == "Sample Project Team"));
        await flow.FinishAsync();
        await Assert.That(phone.App.Connecting).IsNull();
        await Assert.That(phone.App.Session!.Saved.Team).IsEqualTo("Sample Project Team");
        await phone.App.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(phone.App.Session.Lists.TroubleOf(Place.MyWork)).IsNull();
    }

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/web/pullrequest/4821?_a=files", "https://dev.azure.com/fabrikam-sample", "Sample Project")]
    [Arguments("dev.azure.com/fabrikam-sample/_workitems/edit/12", "https://dev.azure.com/fabrikam-sample", null)]
    [Arguments("https://fabrikam-sample.visualstudio.com/Sample%20Project/_workitems/edit/12", "https://fabrikam-sample.visualstudio.com", null)]
    public async Task Any_link_gives_the_address_and_its_project(string link, string address, string? project)
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(link);
        await Assert.That(flow.Address).IsEqualTo(address);
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Token);
        if (project is not null)
        {
            await flow.CheckAsync(Token);
            await Assert.That(flow.Report!.Project!.Name).IsEqualTo(project);
        }
    }

    [Test]
    [Arguments("")]
    [Arguments("http://dev.azure.com/fabrikam-sample")]
    [Arguments("https://dev.azure.com.example/fabrikam-sample")]
    [Arguments("https://example.com/fabrikam-sample")]
    public async Task Another_address_is_refused_with_words(string text)
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(text);
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Address);
        await Assert.That(flow.AddressProblem).IsNotNull();
        await Assert.That(flow.Address).IsEqualTo(text);
    }

    [Test]
    [Arguments(Pretend.NoNetwork, TroubleKind.NoNetwork)]
    [Arguments(Pretend.AskedToWait, TroubleKind.AskedToWait)]
    [Arguments(Pretend.TokenExpired, TroubleKind.TokenRefused)]
    public async Task A_token_that_cannot_be_checked_is_not_kept(Pretend pretend, TroubleKind kind)
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address);
        await flow.CheckAsync(Token);
        flow.Back();
        await Assert.That(flow.Report).IsNull();

        phone.Invented.Pretends = pretend;
        await flow.CheckAsync(Token);
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(flow.Trouble!.Kind).IsEqualTo(kind);
        await Assert.That(flow.Trouble.Text).DoesNotContain(Token);
        await Assert.That(flow.CanFinish).IsFalse();
        await flow.FinishAsync();
        await Assert.That(phone.App.Session).IsNull();
        await Assert.That(phone.App.Settings.Connection).IsNull();
    }

    [Test]
    public async Task A_missing_scope_is_named_with_what_to_tick()
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address);
        phone.Invented.Pretends = Pretend.NoCodeScope;
        await flow.CheckAsync(Token);
        var code = flow.Report!.Parts[0];
        await Assert.That(code.State).IsEqualTo(PartState.Missing);
        await Assert.That(code.Detail!).Contains("Tick Code: Read");
        await Assert.That(flow.Report.Parts[1].State).IsEqualTo(PartState.Works);

        flow.Back();
        phone.Invented.Pretends = Pretend.NoPictures;
        await flow.CheckAsync(Token);
        await Assert.That(flow.Report!.Parts.Single(p => p.Name == "Pictures").State).IsEqualTo(PartState.Without);
    }

    /// <summary>A token made before the app had pipelines connects as before, and is told what would add them.</summary>
    [Test]
    [Arguments(Pretend.NoPipelineScope)]
    [Arguments(Pretend.NoPipelineAccess)]
    public async Task A_token_without_pipelines_is_good_enough(Pretend pretend)
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address + "/Sample%20Project");
        phone.Invented.Pretends = pretend;
        await flow.CheckAsync(Token);
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Ready);
        await Assert.That(flow.Report!.Parts.Single(p => p.Name == "Pipelines and approvals"))
            .IsEqualTo(new TokenPart("Pipelines and approvals", PartState.Without, "Not in this token: they are not shown. Build: Read adds them."));
        await Assert.That(flow.Report.Parts.Where(p => p.State == PartState.Missing)).IsEmpty();
        flow.ChooseTeam(flow.Report.Teams[0]);
        await Assert.That(flow.CanFinish).IsTrue();
    }

    [Test]
    public async Task Another_project_brings_its_own_teams()
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address + "/Sample%20Project");
        await flow.CheckAsync(Token);
        var other = flow.Report!.Projects.First(p => p != flow.Report.Project);
        var before = flow.Report.Teams;
        await flow.ChooseAsync(other);
        await Assert.That(flow.Report.Project).IsEqualTo(other);
        await Assert.That(flow.Report.Teams).IsNotEquivalentTo(before);
        await Assert.That(flow.Report.Teams).Contains(flow.Report.Team!);
    }

    [Test]
    public async Task Going_back_while_it_checks_forgets_the_token()
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address);
        phone.Invented.Pretends = Pretend.Slow;
        var check = flow.CheckAsync(Token);
        await Assert.That(flow.IsChecking).IsTrue();
        flow.Back();
        await check;
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Address);
        await Assert.That(flow.IsChecking).IsFalse();
        await Assert.That(flow.Trouble).IsNull();
        await Assert.That(flow.Report).IsNull();
    }

    [Test]
    public async Task A_phone_that_cannot_keep_the_token_says_so()
    {
        using var phone = new InventedApp(secrets: _ => new BrokenSecretStore());
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address + "/Sample%20Project");
        await flow.CheckAsync(Token);
        await flow.FinishAsync();
        await Assert.That(flow.Trouble!.Text).IsEqualTo(BrokenSecretStore.Problem);
        await Assert.That(phone.App.Settings.Connection).IsNull();
        await Assert.That(phone.App.Session).IsNull();
    }

    /// <summary>What nobody thought of is a line on the screen too, and the button works again.</summary>
    [Test]
    public async Task A_step_that_fails_in_another_way_says_so()
    {
        Exception? fails = null;
        using var phone = new InventedApp(network: inner => new FailingNetwork(inner) { Answer = _ => fails is null ? null : throw fails });
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address + "/Sample%20Project");
        fails = new InvalidOperationException("secret-path");
        await flow.CheckAsync(Token);
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(flow.IsChecking).IsFalse();
        await Assert.That(flow.Trouble!.Text).DoesNotContain("secret-path").And.StartsWith("Could not read");

        fails = null;
        await flow.CheckAsync(Token);
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Ready);
        fails = new InvalidOperationException("secret-path");
        await flow.ChooseAsync(flow.Report!.Projects.First(p => p != flow.Report.Project));
        await Assert.That(flow.IsChecking).IsFalse();
        await Assert.That(flow.Trouble!.Text).DoesNotContain("secret-path").And.Contains("teams of");
    }

    [Test]
    public async Task Settings_that_cannot_be_written_are_said()
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address + "/Sample%20Project");
        await flow.CheckAsync(Token);
        Directory.CreateDirectory(Path.Combine(phone.Folder, "settings.json.new"));
        await flow.FinishAsync();
        await Assert.That(flow.Trouble!.Text).IsEqualTo("The app could not keep this on the phone. Its storage may be full. Try again.");
        await Assert.That(phone.App.Session).IsNull();
        await Assert.That(phone.App.Settings.Connection).IsNull();

        Directory.Delete(Path.Combine(phone.Folder, "settings.json.new"));
        await flow.FinishAsync();
        await Assert.That(phone.App.Session).IsNotNull();
    }
}

internal sealed class BrokenSecretStore : ISecretStore
{
    internal const string Problem = "Android cannot do that.";

    public string Description => "nowhere";

    public string? Read(string key) => throw new SecretStoreException(Problem);

    public void Write(string key, string secret) => throw new SecretStoreException(Problem);

    public bool Delete(string key) => false;
}
