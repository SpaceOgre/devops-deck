using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>What the app takes of its lifetime, without one that ends the tests' UI thread. Avalonia lets nobody write a class for it.</summary>
public class Desktop : DispatchProxy
{
    private readonly Dictionary<string, object?> _values = [];
    private EventHandler<ControlledApplicationLifetimeExitEventArgs>? _exit;

    public string[] Args { set => _values["Args"] = value; }

    public void End() => _exit?.Invoke(this, new ControlledApplicationLifetimeExitEventArgs(0));

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        switch (targetMethod!.Name)
        {
            case "add_Exit":
                _exit += (EventHandler<ControlledApplicationLifetimeExitEventArgs>)args![0]!;
                return null;
            case var name when name.StartsWith("set_", StringComparison.Ordinal):
                _values[name[4..]] = args![0];
                return null;
            case var name when name.StartsWith("get_", StringComparison.Ordinal):
                return _values.GetValueOrDefault(name[4..]);
            default:
                return null;
        }
    }
}

/// <summary>After an update, in the real window: where the restarted app opens, when the person counts as told, and the word that it works.</summary>
public class UpdateEndTests
{
    /// <summary>The very arguments that the installer starts the app with. Told is what was on the screen, and nothing else.</summary>
    [Test]
    public async Task The_restarted_app_ends_on_About_with_the_card()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var updates = test.Services.Updates;
            var (shell, window) = ShellWindow.Create(test);
            var arguments = AppArguments.Parse([.. AppStart.AtAbout]);
            shell.Start(arguments.View);
            new StartActions(window, shell, arguments, fixtureMode: false).RunWhenOpened();
            updates.Show(UpdateExamples.Find("put-back")! with { IsUntold = true }, isFound: false);
            Check(updates.IsUntold, "told before there is a window");
            window.Show();
            try
            {
                await Layouts.UntilAsync(window, () => shell.CurrentPage is SettingsViewModel { IsAboutTab: true }, "Settings › About");
                await Layouts.UntilAsync(window, () => !updates.IsUntold, "the person to be told");
                Check(Cards().Any(c => c.Title?.StartsWith("You are back on", StringComparison.Ordinal) == true), "no card");
                Check(shell.RailBottom.All(i => i.Note is null), "a dot for what was seen");
            }
            finally
            {
                window.Close();
            }

            return found;

            IEnumerable<SettingRow> Cards() => window.GetVisualDescendants().OfType<SettingRow>().Where(r => r.IsEffectivelyVisible);

            void Check(bool holds, string what)
            {
                if (!holds)
                {
                    found.Add(what);
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task On_another_page_it_is_said_by_the_dots_and_the_message_until_About_was_open()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            void Check(bool holds, string what)
            {
                if (!holds)
                {
                    found.Add(what);
                }
            }

            var updates = shell.Services.Updates;
            shell.NavigateTo(MainWindowViewModel.SettingsPage);
            await Layouts.SettleAsync(window);
            updates.Show(UpdateExamples.Find(UpdateExamples.Untold)!, isFound: true);
            await Layouts.SettleAsync(window);
            Check(updates.IsUntold, "told on Settings › General");
            Check(shell.RailBottom.Single(i => i.Key == MainWindowViewModel.SettingsPage).Note == "The new version was not installed", "no dot on the rail");
            Check(window.GetVisualDescendants().OfType<SideMenuItem>().Single(i => i.Title == "About").HasNews, "no dot on About");
            Check(window.GetVisualDescendants().OfType<Button>().Any(b => b is { IsEffectivelyVisible: true, Content: "See why" }), "no button");

            shell.News.DismissCommand.Execute(null);
            await Layouts.SettleAsync(window);
            Check(updates.IsUntold, "told by dismissing the message");

            updates.Show(updates.State, isFound: true);
            shell.News.ShowNewCommand.Execute(null);
            await Layouts.SettleAsync(window);
            Check(shell.CurrentPage is SettingsViewModel { IsAboutTab: true }, "See why does not open About");
            Check(!updates.IsUntold && shell.News.Message is null, "not told by the card");
            Check(updates.State.Problem == UpdateProblem.NotInstalled, "the card is gone");
        });

        await Assert.That(problems).IsEmpty();
    }

    /// <summary>
    /// The app's own start and window, from the state on the disk to the last thing the process does: no part of it is left
    /// out. In a folder with invented files, over the fixtures, with an identity of its own.
    /// </summary>
    [Test]
    [RunOn(TUnit.Core.Enums.OS.Windows)]
    public async Task The_real_app_says_that_it_works_and_closes_to_let_the_installer_work()
    {
        using var folder = new TempFolder();
        var program = folder.File("program");
        var old = Path.Combine(program, AppFiles.FolderOf("0.0.1"));
        Directory.CreateDirectory(old);
        await File.WriteAllTextAsync(Path.Combine(old, "a.dll"), "old");
        var file = new SwapFile(program);
        file.Write(new SwapState(SwapStep.Replacing, "0.0.1", AppVersion.Current, ["a.dll"], []));
        var identity = $"DevOpsDeck.Test.{Guid.NewGuid():N}";
        var told = new List<string>();
        var start = new AppStart(Path.Combine(program, AppFiles.Exe), AppVersion.Current, isRelease: true, folder.File("settings.json"), identity, told.Add) { WorksAfter = TimeSpan.FromMilliseconds(1) };
        var found = new List<string>();

        var code = await Task.Run(() => start.Run(() => InstanceMessage.Show, _ => false, () => null, () => HeadlessApp.RunAsync(OpenAsync).GetAwaiter().GetResult()));

        await Assert.That(found).IsEmpty();
        await Assert.That(code).IsEqualTo(7);
        // The word was given as the last thing: nobody was there to take it, and the app says so.
        await Assert.That(string.Join('|', told)).StartsWith("DevOpsDeck could not be started again.");

        async Task<int> OpenAsync()
        {
            var desktop = DispatchProxy.Create<IClassicDesktopStyleApplicationLifetime, Desktop>();
            ((Desktop)(object)desktop).Args = ["--fixtures", Path.Combine(AppContext.BaseDirectory, "fixtures", "default")];
            // As Main leaves it for the app. The tests' own app has no lifetime, and Avalonia gives a running one no other.
            Program.Start = start;
            try
            {
                new App { ApplicationLifetime = desktop }.OnFrameworkInitializationCompleted();
            }
            finally
            {
                Program.Start = null;
            }

            var window = desktop.MainWindow!;
            Check(!HasOpened(), "opened before its window is");
            window.Show();
            try
            {
                await Layouts.UntilAsync(window, () => !file.Exists, "the update to be over");
                Check(HasOpened(), "not said that it opened");
                Check(!Directory.Exists(old), "the old version is left");

                var closed = false;
                window.Closed += (_, _) => closed = true;
                var viewModel = (MainWindowViewModel)window.DataContext!;
                // The process goes on after this app's end, and so would its requests.
                await viewModel.WhenIdleAsync();
                viewModel.Services.Updates.CloseToInstall();
                await Layouts.SettleAsync(window);
                Check(closed, "open although the installer waits");
            }
            finally
            {
                window.Close();
                ((Desktop)(object)desktop).End();
            }

            return 7;
        }

        bool HasOpened()
        {
            if (!OperatingSystem.IsWindows() || !EventWaitHandle.TryOpenExisting(UpdateStart.OpenedName(identity, Environment.ProcessId), out var said))
            {
                return false;
            }

            said.Dispose();
            return true;
        }

        void Check(bool holds, string what)
        {
            if (!holds)
            {
                found.Add(what);
            }
        }
    }

    [Test]
    public async Task A_version_works_only_after_its_window_has_been_open_for_a_while()
    {
        var said = await HeadlessApp.RunAsync(async () =>
        {
            var said = new List<string>();
            var works = new TaskCompletionSource();
            var window = new Window();
            UpdateProof.Attach(window, TimeSpan.FromMilliseconds(1), () => said.Add("opened"), works.SetResult);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            said.Add("shown");
            window.Show();
            try
            {
                await Layouts.UntilAsync(window, () => works.Task.IsCompleted, "the word that it works");

                // From the tray: not a second time.
                window.Hide();
                window.Show();
                await Layouts.SettleAsync(window);
            }
            finally
            {
                window.Close();
            }

            return said;
        });

        await Assert.That(string.Join(' ', said)).IsEqualTo("shown opened");
    }
}
