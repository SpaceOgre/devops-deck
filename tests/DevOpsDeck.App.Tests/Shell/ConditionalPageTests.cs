using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// A page that exists only for some connections (<see cref="PageDefinition.IsAvailable"/>): the Deployments and Releases
/// pages need a profile's sections. Proved with a page registered only here (the Deployments page uses it too).
/// </summary>
public class ConditionalPageTests
{
    private const string Deploys = "deploys";

    private static readonly AdoOrganization _organisation = AdoOrganization.Parse("https://dev.azure.com/sample-org");

    private static readonly ConnectionProfile _withTargets = new(
        Environments: [new EnvironmentSettings("Test")],
        Deployments: new DeploymentSettings([new DeployTarget("web", "Test", [50], "deploy_test")]));

    [Test]
    public async Task Without_the_profile_section_the_page_is_absent_from_the_rail_and_the_palette()
    {
        using var services = new TestServices(SampleJson.Organisation());
        var viewModel = new MainWindowViewModel(Registry(), services.Services);
        viewModel.Start();

        viewModel.OpenPalette();

        await Assert.That(viewModel.RailTop.Select(r => r.Key)).IsEquivalentTo(["home", "other"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(viewModel.BuildCommands().Select(c => c.Title)).DoesNotContain("Go to Deploys");
    }

    [Test]
    public async Task With_the_profile_section_the_page_is_on_the_rail_in_its_place_and_in_the_palette()
    {
        using var services = new TestServices(SampleJson.Organisation());
        Seed(services, _withTargets);
        var viewModel = new MainWindowViewModel(Registry(), services.Services);
        viewModel.Start(Deploys);

        viewModel.OpenPalette();

        await Assert.That(viewModel.CurrentPageKey).IsEqualTo(Deploys);
        await Assert.That(viewModel.RailTop.Select(r => r.Key)).IsEquivalentTo(["home", Deploys, "other"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(viewModel.RailTop[1].IsActive).IsTrue();
        await Assert.That(viewModel.BuildCommands().Select(c => c.Title)).Contains("Go to Deploys");
    }

    [Test]
    public async Task A_saved_connection_loaded_after_the_window_is_built_still_puts_the_page_on_the_rail()
    {
        // The app builds the window's view model, then loads the saved connection (which raises no Changed), then starts.
        using var services = new TestServices(SampleJson.Organisation());
        var viewModel = new MainWindowViewModel(Registry(), services.Services);
        Seed(services, _withTargets);

        viewModel.Start();

        await Assert.That(viewModel.RailTop.Select(r => r.Key)).IsEquivalentTo(["home", Deploys, "other"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Navigating_to_it_without_the_section_shows_home_and_never_creates_it()
    {
        using var services = new TestServices(SampleJson.Organisation());
        Seed(services, ConnectionProfile.None);
        var created = 0;
        var viewModel = new MainWindowViewModel(Registry(() => created++), services.Services);

        viewModel.Start(Deploys);
        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("home");
        viewModel.NavigateTo("other");
        viewModel.NavigateTo(Deploys);

        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("home");
        await Assert.That(created).IsEqualTo(0);
    }

    [Test]
    public async Task The_view_argument_lists_only_pages_that_exist_and_says_what_a_missing_one_needs()
    {
        var registry = Registry();
        var connected = Connection(_withTargets);
        var plain = Connection(ConnectionProfile.None);

        await Assert.That(registry.ViewProblem(Deploys, connected)).IsNull();
        await Assert.That(registry.ViewProblem("home", plain)).IsNull();
        await Assert.That(registry.ViewProblem(Deploys, plain)).IsEqualTo(
            "--view: deploys needs a profile with a deployments section; expected home, connect, other, settings or palette.");
        await Assert.That(registry.ViewProblem(Deploys, null)).StartsWith("--view: deploys needs a profile with a deployments section");
        await Assert.That(registry.ViewProblem("nowhere", plain)).IsEqualTo(
            "--view: unknown page 'nowhere'; expected home, connect, other, settings or palette.");
        await Assert.That(registry.ViewProblem("nowhere", connected)).IsEqualTo(
            "--view: unknown page 'nowhere'; expected home, deploys, connect, other, settings or palette.");
    }

    [Test]
    public async Task A_connection_change_that_drops_the_section_goes_home_and_takes_it_off_the_rail()
    {
        using var services = new TestServices(SampleJson.Organisation());
        Seed(services, _withTargets);
        var viewModel = new MainWindowViewModel(Registry(), services.Services);
        viewModel.Start(Deploys);
        await Assert.That(viewModel.CurrentPageKey).IsEqualTo(Deploys);

        // As importing a profile without the section, or another connection, does.
        await services.Services.Connection.SaveAsync(_organisation, SampleJson.Token, "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, "Test User");

        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("home");
        await Assert.That(viewModel.RailTop.Select(r => r.Key)).DoesNotContain(Deploys);
        await Assert.That(viewModel.RailTop[0].IsActive).IsTrue();
        await Assert.That(viewModel.IsPageCreated(Deploys)).IsFalse();
    }

    [Test]
    public async Task Disconnecting_on_the_page_goes_home_without_throwing()
    {
        using var services = new TestServices(SampleJson.Organisation());
        Seed(services, _withTargets);
        var registry = Registry(requiresConnection: false);
        var viewModel = new MainWindowViewModel(registry, services.Services);
        viewModel.Start(Deploys);

        await services.Services.Connection.DisconnectAsync();

        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("home");
        await Assert.That(viewModel.RailTop.Select(r => r.Key)).DoesNotContain(Deploys);
    }

    [Test]
    public async Task A_connection_change_that_brings_the_section_puts_the_page_on_the_rail_and_keeps_the_page_shown()
    {
        using var services = new TestServices(SampleJson.Organisation());
        Seed(services, ConnectionProfile.None);
        var viewModel = new MainWindowViewModel(Registry(), services.Services);
        viewModel.Start("other");

        await services.Services.Connection.SaveAsync(
            _organisation, SampleJson.Token, "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, "Test User", profile: _withTargets);

        await Assert.That(viewModel.RailTop.Select(r => r.Key)).IsEquivalentTo(["home", Deploys, "other"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("other");
        await Assert.That(viewModel.RailTop[2].IsActive).IsTrue();
        viewModel.NavigateTo(Deploys);
        await Assert.That(viewModel.CurrentPageKey).IsEqualTo(Deploys);
    }

    [Test]
    public async Task A_page_without_a_condition_is_always_available()
    {
        var page = new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, _ => new object());

        await Assert.That(page.AvailableFor(null)).IsTrue();
        await Assert.That(page.AvailableFor(Connection(ConnectionProfile.None))).IsTrue();
    }

    private static FeatureRegistry Registry(Action? onCreate = null, bool requiresConnection = true)
    {
        var registry = new FeatureRegistry();
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, _ => new object()));
        registry.AddPage(new PageDefinition(Deploys, "Deploys", "Icon.Home", RailPlacement.Top, _ =>
        {
            onCreate?.Invoke();
            return new object();
        })
        {
            RequiresConnection = requiresConnection,
            IsAvailable = connection => connection?.Profile.HasDeployments == true,
            Needs = "a profile with a deployments section",
        });
        registry.AddPage(new PageDefinition("connect", "Connect", "Icon.Home", RailPlacement.None, _ => new object()) { RecreateOnConnectionChange = true });
        registry.AddPage(new PageDefinition("other", "Other", "Icon.Home", RailPlacement.Top, _ => new object()));
        registry.AddPage(new PageDefinition("settings", "Settings", "Icon.Settings", RailPlacement.Bottom, _ => new object()));
        return registry;
    }

    private static void Seed(TestServices services, ConnectionProfile profile)
    {
        services.Services.Settings.Save(new DevOpsDeck.App.Shared.Settings.AppSettings(Connection: DevOpsDeck.App.Shared.Settings.SavedConnection.Create(
            "https://dev.azure.com/sample-org/", "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId,
            "Test User", null, profile)));
        services.Secrets.Write("pat/sample-org", SampleJson.Token);
        services.Services.Connection.LoadSaved();
    }

    private static ActiveConnection Connection(ConnectionProfile profile)
    {
#pragma warning disable CA2000 // The transport is not used: only the profile is read.
        var http = new AdoHttp(new HttpClient(), _organisation, new DevOpsDeck.AzureDevOps.Auth.PatCredential(SampleJson.Token));
#pragma warning restore CA2000
        return new ActiveConnection(http, "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, profile: profile);
    }
}
