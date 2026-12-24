using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The order of a start and an end around the app itself: the claim to be the one instance, an update that was cut short, the
/// libraries, the app, and after it the word to an installer that waits. A class of its own because the tests' invented app
/// (<c>tests/DevOpsDeck.SwapApp</c>) starts by it too.
/// </summary>
/// <param name="exe">The running exe.</param>
/// <param name="version">Its version.</param>
/// <param name="isRelease">Whether release.yml built it: only such a copy has updates.</param>
/// <param name="settings">The settings file.</param>
/// <param name="identity">The single instance's identity.</param>
/// <param name="tell">Shows the person a text without the app.</param>
/// <param name="done">Told after each change on the disk; the tests cut the process there.</param>
internal sealed class AppStart(string exe, string version, bool isRelease, string settings, string identity, Action<string> tell, Action<string>? done = null)
{
    /// <summary>What the app is started with after an update: Settings › About, where it was asked for.</summary>
    public static readonly IReadOnlyList<string> AtAbout = [AppArguments.ViewArgument, MainWindowViewModel.SettingsPage, AppArguments.ActionArgument, "tab:about"];

    private readonly string _program = Path.GetDirectoryName(exe)!;
    private Func<bool>? _goOn;

    /// <summary>This process's claim to be the one running instance, or null (it takes no part, or another holds it).</summary>
    public SingleInstance? Instance { get; private set; }

    /// <summary>An update that this start found, or null.</summary>
    public UpdateStart? Update { get; private set; }

    /// <summary>
    /// What this start was to ask of another process, when it got so far and none took it: the app does it itself. Null otherwise.
    /// </summary>
    public string? Asked { get; private set; }

    /// <summary>The installer, when this process is one and may be (<see cref="InstallerProcess.Argument"/>).</summary>
    public UpdateInstaller? Installer(TimeSpan? closeLimit = null, TimeSpan? startLimit = null) =>
        OperatingSystem.IsWindows() && isRelease
            ? new UpdateInstaller(exe, settings, identity, tell, done)
            {
                CloseLimit = closeLimit ?? TimeSpan.FromSeconds(30),
                StartLimit = startLimit ?? TimeSpan.FromMinutes(2),
            }
            : null;

    /// <summary>Restart and update: <paramref name="letGo"/> is the last thing this process does.</summary>
    public void OnExit(Func<bool> letGo) => _goOn = letGo;

    /// <summary>Runs the app; gives its exit code.</summary>
    /// <param name="message">What this start asks of another process that goes on for it; null when it takes no part.</param>
    /// <param name="handOver">Hands that over to the running instance, true when it answered.</param>
    /// <param name="useLibraries">Makes the libraries ready; says what is wrong with them, or null.</param>
    /// <param name="app">The app itself.</param>
    public int Run(Func<string>? message, Func<string, bool> handOver, Func<string?> useLibraries, Func<int> app)
    {
        if (message is not null)
        {
            Instance = SingleInstance.TryClaim(identity);
            if (Instance is null)
            {
                if (handOver(Ask()))
                {
                    return 0;
                }

                // It was ending, and is gone now: this is the one instance after all.
                Instance = SingleInstance.TryClaim(identity);
            }

            if (OperatingSystem.IsWindows() && isRelease)
            {
                Update = new UpdateStart(_program, version, settings, identity, Ask, done);
                if (!Update.GoesOn(isOnly: Instance is not null))
                {
                    Instance?.Dispose();
                    return 0;
                }
            }
        }

        try
        {
            if (useLibraries() is { } problem)
            {
                // A new version that is watched says it by its end.
                if (Update?.IsFirst != true)
                {
                    tell(problem);
                }

                return 1;
            }

            return app();
        }
        finally
        {
            Instance?.Dispose();
            if (_goOn?.Invoke() == false)
            {
                StartAgain();
            }
        }

        // Once: a click comes only once.
        string Ask() => Asked ??= message!();
    }

    // The installer is gone: the app must not be too. It says what happened.
    private void StartAgain()
    {
        try
        {
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, AtAbout) { UseShellExecute = false, WorkingDirectory = _program });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            tell("DevOpsDeck could not be started again. Start it as usual: the version you had is still there.");
        }
    }
}
