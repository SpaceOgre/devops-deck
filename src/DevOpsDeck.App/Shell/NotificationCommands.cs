using System.Globalization;
using System.Runtime.Versioning;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Notifications.Windows;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The command-line verbs that touch the notification registration without opening a window, run from <c>Program.Main</c>
/// before Avalonia starts:
/// <list type="bullet">
/// <item><c>--unregister</c>: what Settings' "Remove the registration" does (turns "Notify me" off, clears the app's
/// notifications, deletes its keys and icon), for a user who deletes the app's folder; prints what was removed.</item>
/// <item><c>--toast-check &lt;step&gt;</c>: the real check of <c>tools/notifications/check.ps1</c>, always with the check's
/// own identity (<see cref="ToastIdentity.Check"/>), never the app's: register, show, history, setting, serve, probe,
/// unregister. It shows silent toasts that go straight to the notification centre.</item>
/// </list>
/// </summary>
internal static class NotificationCommands
{
    public const string CheckArgument = "--toast-check";

    /// <summary>Where <c>--toast-check serve</c> writes each activation it receives (the check reads it).</summary>
    public static string CheckFolder => Path.Combine(Path.GetTempPath(), "DevOpsDeckNotificationCheck");

    /// <summary>Removes the app's registration; 0 when done (also when there was nothing), 1 when something failed.</summary>
    public static int Unregister(TextWriter output)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            output.WriteLine("Nothing to remove: DevOpsDeck registers for notifications on Windows only.");
            return 0;
        }

        var paths = AppPaths.ForCurrentUser();
        using var log = new FileAppLog(paths.LogDirectory);
        var settings = new SettingsStore(paths.SettingsFile);
        var options = settings.Current.NotificationOptions;
        if (options.Enabled)
        {
            _ = settings.Update(s => s with { Notifications = options with { Enabled = false } });
            output.WriteLine("Turned \"Notify me\" off in the settings.");
        }

        var toasts = new WindowsToasts(ToastIdentity.App);
        using var registrar = new WindowsNotificationRegistrar(
            ToastIdentity.App,
            new UserRegistry(),
            toasts,
            Environment.ProcessPath ?? "DevOpsDeck.exe",
            Path.Combine(paths.DataDirectory, NotificationIcon.FileName),
            () => null,
            _ => { },
            log);
        var removed = registrar.Unregister();
        output.WriteLine(removed.Count == 0 ? "Nothing was registered." : "Removed:");
        foreach (var part in removed)
        {
            output.WriteLine($"  {part}");
        }

        var left = new NotificationRegistration(new UserRegistry(), ToastIdentity.App).AllKeys.Where(new UserRegistry().KeyExists).ToList();
        foreach (var key in left)
        {
            output.WriteLine($"Still there: HKEY_CURRENT_USER\\{key}");
        }

        return left.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// Runs one step of the real check (<c>--toast-check &lt;step&gt; [value]</c>), printing what it found; 2 for a wrong
    /// step, 1 when a call failed.
    /// </summary>
    public static int Check(IReadOnlyList<string> args, TextWriter output)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            output.WriteLine("The notification check runs on Windows 10 1809 or later only.");
            return 2;
        }

        var step = args.Count > 1 ? args[1] : string.Empty;
        var value = args.Count > 2 ? args[2] : null;
        try
        {
            return RunCheck(step, value, output);
        }
        catch (ToastPlatformException ex)
        {
            output.WriteLine($"Failed: {ex.Operation}, HRESULT 0x{ex.HResult:X8}");
            return 1;
        }
    }

    [SupportedOSPlatform("windows10.0.17763")]
    private static int RunCheck(string step, string? value, TextWriter output)
    {
        var identity = ToastIdentity.Check;
        var toasts = new WindowsToasts(identity);
        var registration = new NotificationRegistration(new UserRegistry(), identity);
        switch (step)
        {
            case "register":
                // value: the icon file to name (the repository's tools/app-icon/AppIcon.png); the check writes no file of its own.
                var exe = Environment.ProcessPath!;
                output.WriteLine($"Registration: {registration.Apply(exe, value ?? Path.Combine(CheckFolder, "none.png"))}");
                foreach (var wanted in registration.Wanted(exe, value ?? Path.Combine(CheckFolder, "none.png")))
                {
                    output.WriteLine($"  HKEY_CURRENT_USER\\{wanted.SubKey} {wanted.Name ?? "(default)"} = {wanted.Value}");
                }

                return 0;

            case "setting":
                var reading = toasts.ReadSetting();
                output.WriteLine($"Setting: {reading.Setting}{(reading.HResult is { } hr ? $" (HRESULT 0x{hr:X8})" : string.Empty)}");
                return 0;

            case "show":
                // value: the pull request id the sample is about (its tag), so a second show with the same id replaces the first.
                var id = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 4821;
                var log = new CheckLog(output);
                var notifier = new WindowsToastNotifier(toasts, log, silent: true);
                notifier.Show(new NotificationToast(
                    NotificationKind.ReviewRequested,
                    $"review:{id}",
                    "Review requested by Noor Sample",
                    $"!{id} Check <escaping> & \"quotes\" 🚀 · sample-repository",
                    new ItemRef("pullrequest", id.ToString(CultureInfo.InvariantCulture)),
                    null,
                    "check",
                    1,
                    DateTimeOffset.UtcNow + NotificationService.Expiry));
                return log.Failed ? 1 : PrintHistory(toasts, output);

            case "history":
                return PrintHistory(toasts, output);

            case "serve":
                // What COM starts (LocalServer32 names "--toast-check serve"), or the check itself for a warm instance:
                // registers the activator and writes every click's arguments, as the app reads them, to activations.log.
                var seconds = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? Math.Clamp(s, 1, 120) : 15;
                Directory.CreateDirectory(CheckFolder);
                var file = Path.Combine(CheckFolder, "activations.log");
                var gate = new Lock();
                var cookie = ToastActivator.Register(identity.ActivatorClsid, arguments =>
                {
                    var read = NotificationActivation.TryParse(arguments, out var activation)
                        ? $"accepted kind={(activation.Kind is { } k ? NotificationKinds.Name(k) : NotificationActivation.TestKind)} item={activation.Item?.ToString() ?? "none"}"
                        : "refused";
                    lock (gate)
                    {
                        File.AppendAllText(file, $"{DateTimeOffset.Now:O} pid={Environment.ProcessId} args={arguments} {read}{Environment.NewLine}");
                    }
                });
                File.AppendAllText(file, $"{DateTimeOffset.Now:O} pid={Environment.ProcessId} serving for {seconds} s{Environment.NewLine}");
                Thread.Sleep(TimeSpan.FromSeconds(seconds));
                ToastActivator.Revoke(cookie);
                return 0;

            case "probe":
                // What Windows does after a click: create the activator as a local server (warm: the serving instance; cold: COM
                // starts the exe), then Activate with these arguments.
                var started = System.Diagnostics.Stopwatch.StartNew();
                ToastActivator.Probe(identity.ActivatorClsid, identity.AppId, value ?? "kind=review-requested&item=pullrequest:4821");
                output.WriteLine($"Activate returned S_OK in {started.ElapsedMilliseconds} ms.");
                return 0;

            case "unregister":
                toasts.Clear();
                var removed = registration.Remove();
                output.WriteLine(removed.Count == 0 ? "Nothing was registered." : "Removed:");
                foreach (var key in removed)
                {
                    output.WriteLine($"  HKEY_CURRENT_USER\\{key}");
                }

                output.WriteLine($"History afterwards: {toasts.ReadHistory().Count} notifications.");
                return 0;

            default:
                output.WriteLine($"{CheckArgument}: expected register [icon.png], setting, show [id], history, serve [seconds], probe [arguments] or unregister.");
                return 2;
        }
    }

    [SupportedOSPlatform("windows10.0.17763")]
    private static int PrintHistory(WindowsToasts toasts, TextWriter output)
    {
        var history = toasts.ReadHistory();
        output.WriteLine($"History: {history.Count} notifications.");
        foreach (var toast in history)
        {
            output.WriteLine($"  group={toast.Group} tag={toast.Tag} expires={toast.ExpiresAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? "none"}");
        }

        return 0;
    }

    // The notifier's log lines on the console, so the check shows what the app would log.
    private sealed class CheckLog(TextWriter output) : IAppLog
    {
        public bool Failed { get; private set; }

        public void Write(LogLevel level, string area, string message)
        {
            Failed |= level != LogLevel.Info;
            output.WriteLine($"{level} {area}: {message}");
        }
    }
}
