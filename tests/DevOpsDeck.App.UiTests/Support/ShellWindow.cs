using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>
/// The app's real main window over the fixtures, for a rule about focus, keys or layout that needs the whole window. Several
/// cases of one such rule share a window (each says where it is in its message); a new one is for a rule about starting.
/// </summary>
internal static class ShellWindow
{
    /// <summary>
    /// The window with every feature registered and the saved connection loaded, not shown or started yet (the caller
    /// chooses the order: <c>Show</c>, then <c>Start</c>, as the app does). Call on the headless UI thread.
    /// </summary>
    /// <param name="test">The services, usually <c>DefaultFixtures.Services()</c>.</param>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    /// <param name="avatars">Whether it shows people's pictures (requests of their own), as the app does.</param>
    public static (MainWindowViewModel Shell, MainWindow Window) Create(TestServices test, double width = 1440, double height = 900, bool avatars = false)
    {
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        var window = new MainWindow(builder.Views) { DataContext = shell, Width = width, Height = height };
        if (avatars)
        {
            Avatar.SetSource(window, test.Services.Avatars);
        }

        return (shell, window);
    }

    /// <summary>Runs <paramref name="body"/> in the window as <see cref="RunAsync(Func{MainWindow, MainWindowViewModel, TestServices, List{string}, Task}, Action{DefaultFixtures}, bool, string, double)"/>, without the services.</summary>
    public static Task<List<string>> RunAsync(Func<MainWindow, MainWindowViewModel, List<string>, Task> body) =>
        RunAsync((window, shell, _, found) => body(window, shell, found));

    /// <summary>
    /// The window on <paramref name="startPage"/>, shown and idle, 900 px high, with people's pictures; gives back what
    /// <paramref name="body"/> found wrong. <paramref name="before"/> runs before the start (to hold requests), and with
    /// <paramref name="waitIdle"/> false the body starts while the first page may still be loading. <paramref name="fixtures"/>
    /// makes another set than the default one.
    /// </summary>
    public static Task<List<string>> RunAsync(
        Func<MainWindow, MainWindowViewModel, TestServices, List<string>, Task> body,
        Action<DefaultFixtures>? before = null,
        bool waitIdle = true,
        string startPage = MainWindowViewModel.HomePage,
        double width = 1440,
        Func<DefaultFixtures>? fixtures = null) =>
        HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var azure = fixtures?.Invoke() ?? new DefaultFixtures();
            before?.Invoke(azure);
            using var test = azure.Services();
            var (shell, window) = Create(test, width, avatars: true);
            shell.Start(startPage);
            window.Show();
            try
            {
                if (waitIdle)
                {
                    await shell.WhenIdleAsync();
                }

                await Layouts.SettleAsync(window);
                await body(window, shell, test, found);
            }
            finally
            {
                window.Close();
            }

            return found;
        });
}
