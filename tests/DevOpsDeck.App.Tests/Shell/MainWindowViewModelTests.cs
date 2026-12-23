using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

public class MainWindowViewModelTests
{
    [Test]
    public async Task Settings_back_updates_when_the_return_page_is_switched_off()
    {
        using var services = new TestServices();
        services.Services.Settings.Update(s => s with { MergeQueue = s.MergeQueueOptions with { ShowPage = true } });
        var registry = new FeatureRegistry();
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, _ => new object()));
        registry.AddPage(new PageDefinition("queue", "Queue", "Icon.MergeQueue", RailPlacement.Top, _ => new object())
        {
            IsSwitchedOn = s => s.MergeQueueOptions.ShowPage,
        });
        registry.AddPage(new PageDefinition("settings", "Settings", "Icon.Settings", RailPlacement.Bottom,
            ctx => new SettingsViewModel(ctx.Services, ctx.Navigator)));
        var shell = new MainWindowViewModel(registry, services.Services);
        shell.Start("queue");
        shell.NavigateTo("settings");
        var settings = (SettingsViewModel)shell.CurrentPage!;
        var notified = false;
        settings.PropertyChanged += (_, e) => notified |= e.PropertyName == nameof(settings.CanGoBack);
        await Assert.That(settings.CanGoBack).IsTrue();
        services.Services.Settings.Update(s => s with { MergeQueue = s.MergeQueueOptions with { ShowPage = false } });
        await Assert.That(settings.CanGoBack).IsTrue();
        await Assert.That(notified).IsTrue();
        shell.Back();
        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");
    }
    [Test]
    public async Task Settings_back_returns_to_cached_page_and_its_pane()
    {
        using var services = new TestServices();
        var viewModel = new MainWindowViewModel(Registry(), services.Services);
        viewModel.Start();
        var page = viewModel.CurrentPage;
        viewModel.Panes.Focus(Pane.Detail);
        viewModel.NavigateTo("settings");
        viewModel.NavigateTo("settings");
        viewModel.Back();
        await Assert.That(viewModel.CurrentPage).IsSameReferenceAs(page);
        await Assert.That(viewModel.Panes.Focused).IsEqualTo(Pane.Detail);
    }

    [Test]
    public async Task Settings_started_without_history_stays_open()
    {
        using var services = new TestServices();
        var viewModel = new MainWindowViewModel(Registry(), services.Services);
        viewModel.Start("settings");
        viewModel.Back();
        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("settings");
    }
    [Test]
    public async Task Exposes_app_name_and_version_in_title()
    {
        using var services = new TestServices();
        var viewModel = new MainWindowViewModel(new FeatureRegistry(), services.Services);

        await Assert.That(viewModel.Version).IsNotEmpty();
        await Assert.That(viewModel.Version).DoesNotContain("+");
        await Assert.That(viewModel.Title).StartsWith(MainWindowViewModel.AppName);
        await Assert.That(viewModel.Title).Contains(viewModel.Version);
    }

    [Test]
    public async Task Rail_follows_the_registered_pages_and_their_placement()
    {
        using var services = new TestServices();
        var viewModel = new MainWindowViewModel(Registry(), services.Services);

        await Assert.That(viewModel.RailTop.Select(r => r.Key)).IsEquivalentTo(["home", "other"]);
        await Assert.That(viewModel.RailBottom.Select(r => r.Key)).IsEquivalentTo(["settings"]);
        await Assert.That(viewModel.RailBottom[0].ToolTip).IsEqualTo("Settings (Ctrl+,)");
    }

    [Test]
    public async Task Navigation_creates_a_page_once_and_marks_its_rail_item()
    {
        using var services = new TestServices();
        var created = 0;
        var registry = Registry(() => created++);
        var viewModel = new MainWindowViewModel(registry, services.Services);

        viewModel.Start();
        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("home");
        viewModel.NavigateTo("settings");
        viewModel.NavigateTo("home");

        await Assert.That(created).IsEqualTo(1);
        await Assert.That(viewModel.RailTop[0].IsActive).IsTrue();
        await Assert.That(viewModel.RailBottom[0].IsActive).IsFalse();
    }

    [Test]
    public async Task Start_falls_back_to_home_for_an_unknown_view()
    {
        using var services = new TestServices();
        var viewModel = new MainWindowViewModel(Registry(), services.Services);

        viewModel.Start("nowhere");

        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("home");
    }

    [Test]
    public async Task Shown_and_hidden_reach_the_page()
    {
        using var services = new TestServices();
        var page = new LifecyclePage();
        var registry = new FeatureRegistry();
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, _ => page));
        registry.AddPage(new PageDefinition("settings", "Settings", "Icon.Settings", RailPlacement.Bottom, _ => new object()));
        var viewModel = new MainWindowViewModel(registry, services.Services);

        viewModel.Start();
        viewModel.NavigateTo("settings");

        await Assert.That(page.Events).IsEquivalentTo(["shown", "hidden"]);
    }

    [Test]
    public async Task Palette_lists_go_to_refresh_and_feature_commands()
    {
        using var services = new TestServices();
        var registry = new FeatureRegistry();
        var page = new LifecyclePage();
        registry.AddPage(new PageDefinition("home", "My work", "Icon.Home", RailPlacement.Top, _ => page));
        registry.AddCommands(_ => [new PaletteCommand("Say hello", () => { })]);
        var viewModel = new MainWindowViewModel(registry, services.Services);
        viewModel.Start();

        viewModel.OpenPalette();

        await Assert.That(viewModel.Palette.IsOpen).IsTrue();
        await Assert.That(viewModel.BuildCommands().Select(c => c.Title)).IsEquivalentTo(["Go to My work", "Refresh", "Say hello"]);
        viewModel.Palette.Filter = "refresh";
        viewModel.Palette.RunSelected();
        await Assert.That(page.Refreshed).IsEqualTo(1);
        await Assert.That(viewModel.Palette.IsOpen).IsFalse();
    }

    [Test]
    [Arguments("exit")]
    [Arguments("quit")]
    [Arguments("close")]
    public async Task Exit_is_listed_last_found_as_quit_or_close_and_asks_the_shell_to_close(string word)
    {
        using var services = new TestServices();
        var registry = new FeatureRegistry();
        registry.AddPage(new PageDefinition("home", "My work", "Icon.Home", RailPlacement.Top, _ => new LifecyclePage()));
        var exit = new RecordingExit();
        var viewModel = new MainWindowViewModel(registry, services.Services, exit);
        viewModel.Start();

        viewModel.OpenPalette();
        await Assert.That(viewModel.BuildCommands()[^1].Title).IsEqualTo(ShellCommands.ExitCommandTitle);
        viewModel.Palette.Filter = word;

        await Assert.That(viewModel.Palette.Items.Select(c => c.Title)).IsEquivalentTo(["Exit"]);
        viewModel.Palette.RunSelected();
        await Assert.That(exit.Calls).IsEqualTo(1);
        // No confirm dialog: nothing waits in the action pipeline.
        await Assert.That(services.Services.Actions.Pending).IsNull();
    }

    [Test]
    public async Task Without_a_way_to_close_the_palette_has_no_exit()
    {
        using var services = new TestServices();
        var viewModel = new MainWindowViewModel(new FeatureRegistry(), services.Services);

        await Assert.That(viewModel.BuildCommands().Select(c => c.Title)).DoesNotContain(ShellCommands.ExitCommandTitle);
    }

    private sealed class RecordingExit : IAppExit
    {
        public int Calls { get; private set; }

        public void Close() => Calls++;
    }

    [Test]
    public async Task A_duplicate_page_name_is_refused()
    {
        var registry = new FeatureRegistry();
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, _ => new object()));

        await Assert.That(() => registry.AddPage(new PageDefinition("HOME", "Again", "Icon.Home", RailPlacement.Top, _ => new object())))
            .Throws<InvalidOperationException>();
    }

    private static FeatureRegistry Registry(Action? onCreateHome = null)
    {
        var registry = new FeatureRegistry();
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, _ =>
        {
            onCreateHome?.Invoke();
            return new object();
        }));
        registry.AddPage(new PageDefinition("connect", "Connect", "Icon.Home", RailPlacement.None, _ => new object()));
        registry.AddPage(new PageDefinition("other", "Other", "Icon.Home", RailPlacement.Top, _ => new object()));
        registry.AddPage(new PageDefinition("settings", "Settings", "Icon.Settings", RailPlacement.Bottom, _ => new object()) { Shortcut = "Ctrl+," });
        return registry;
    }

    private sealed class LifecyclePage : IPageLifecycle, IRefreshable
    {
        public List<string> Events { get; } = [];

        public int Refreshed { get; private set; }

        public void OnShown() => Events.Add("shown");

        public void OnHidden() => Events.Add("hidden");

        public void Refresh() => Refreshed++;
    }

    [Test]
    public async Task A_page_that_needs_a_connection_opens_connect_without_one()
    {
        using var services = new TestServices();
        var registry = Registry();
        registry.AddPage(new PageDefinition("work", "Work", "Icon.Home", RailPlacement.Top, _ => new object()) { RequiresConnection = true });
        var viewModel = new MainWindowViewModel(registry, services.Services);

        viewModel.Start("work");

        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("connect");
    }

    [Test]
    public async Task Saving_a_connection_drops_connection_pages_and_leaves_connect_for_home()
    {
        using var services = new TestServices(SampleJson.Organisation());
        var registry = new FeatureRegistry();
        var homes = 0;
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, _ => new DisposablePage(() => homes++)) { RequiresConnection = true });
        registry.AddPage(new PageDefinition("connect", "Connect", "Icon.Home", RailPlacement.None, _ => new object()) { RecreateOnConnectionChange = true });
        var viewModel = new MainWindowViewModel(registry, services.Services);
        viewModel.Start();
        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("connect");

        await services.Services.Connection.SaveAsync(DevOpsDeck.AzureDevOps.AdoOrganization.Parse("https://dev.azure.com/sample-org"), SampleJson.Token, "P", Guid.NewGuid(), "T", Guid.NewGuid(), "Test User");

        await Assert.That(viewModel.CurrentPageKey).IsEqualTo("home");
        await Assert.That(homes).IsEqualTo(1);
        await Assert.That(viewModel.IsPageCreated("connect")).IsFalse();
    }

    private sealed class DisposablePage : IDisposable
    {
        public DisposablePage(Action created) => created();

        public void Dispose()
        {
        }
    }
}
