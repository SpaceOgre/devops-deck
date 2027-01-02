using Avalonia;

namespace DevOpsDeck.App;

internal static class Program
{
    // Don't use Avalonia, third-party APIs or SynchronizationContext-reliant code before
    // AppMain is called: things aren't initialized yet.
    [STAThread]
    public static int Main(string[] args)
    {
        Shell.StartupStages.Begin(args);
        // The notification verbs run without a window, before Avalonia starts (Shell/NotificationCommands).
        if (args.Length > 0 && string.Equals(args[0], Shell.NotificationCommands.CheckArgument, StringComparison.Ordinal))
        {
            return Shell.NotificationCommands.Check(args, Console.Out);
        }

        if (args.Length > 0 && string.Equals(args[0], Shell.InstanceCheck.Argument, StringComparison.Ordinal))
        {
            return Shell.InstanceCheck.Run(args, Console.Out);
        }

        // The new version's exe, from its own folder, puts itself in its place (docs/agents/updates.md).
        if (args.Length > 0 && string.Equals(args[0], Shared.Updates.InstallerProcess.Argument, StringComparison.Ordinal))
        {
            return OperatingSystem.IsWindows() && Prepared(Shell.PlainMessage.Show).Installer() is { } installer
                ? installer.Run(Console.In, Console.Out)
                : 1;
        }

        var arguments = Shell.AppArguments.Parse(args);
        if (arguments.Unregister)
        {
            if (OperatingSystem.IsWindows())
            {
                Shared.Notifications.Windows.ParentConsole.AttachWhenNotRedirected();
            }

            return Shell.NotificationCommands.Unregister(Console.Out);
        }

        // One instance per user and session: a second ordinary start hands over to the first (shows its window, or opens a
        // toast click's item there) and exits. Fixture mode, the gallery, screenshots and the probes take no part.
        var takesPart = Shell.SingleInstance.TakesPart(args, arguments);
        Start = Prepared(tell: takesPart ? Shell.PlainMessage.Show : Console.Error.WriteLine);
        return Start.Run(
            takesPart ? () => Shell.InstanceHandOver.Message(arguments) : null,
            HandsOver,
            UseLibraries,
            () => WithMenusInPictures(BuildAvaloniaApp(), arguments).StartWithClassicDesktopLifetime(args));
    }

    // A menu is a window of its own, which --screenshot's picture of the app's window would not hold.
    private static AppBuilder WithMenusInPictures(AppBuilder builder, Shell.AppArguments arguments) =>
        arguments.ScreenshotPath is not null ? builder.With(new Win32PlatformOptions { OverlayPopups = true }) : builder;

    /// <summary>This process's start, which the app takes from here; null without one, as in the designer.</summary>
    internal static Shell.AppStart? Start { get; set; }

    private static Shell.AppStart Prepared(Action<string> tell) => new(
        Environment.ProcessPath!,
        Shell.AppVersion.Current,
        Shell.AppVersion.IsRelease,
        Shared.Settings.AppPaths.ForCurrentUser().SettingsFile,
        Shell.SingleInstance.AppIdentity,
        tell);

    private static bool HandsOver(string message)
    {
        if (Shell.InstanceHandOver.Send(message))
        {
            return true;
        }

        // The running instance did not answer (hung, or exiting): start as before, a second instance.
        Console.Error.WriteLine("DevOpsDeck is already running but did not answer; starting a second window.");
        return false;
    }

    private static string? UseLibraries() =>
        OperatingSystem.IsWindows() ? Shell.NativeLibraries.Use(AppContext.BaseDirectory, Shell.AppVersion.Current) : null;

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
