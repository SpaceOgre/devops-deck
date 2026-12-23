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
        if (Shell.SingleInstance.TakesPart(args, arguments))
        {
            Instance = Shell.SingleInstance.TryClaim(Shell.SingleInstance.AppIdentity);
            if (Instance is null)
            {
                if (Shell.InstanceHandOver.Run(arguments))
                {
                    return 0;
                }

                // The running instance did not answer (hung, or exiting): start as before, a second instance.
                Console.Error.WriteLine("DevOpsDeck is already running but did not answer; starting a second window.");
            }
        }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance?.Dispose();
        }
    }

    /// <summary>This process's claim to be the one running instance, or null (it takes no part, or another holds it).</summary>
    internal static Shell.SingleInstance? Instance { get; private set; }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
