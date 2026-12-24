using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The second half of an update, by the new version's own exe from its folder (<see cref="InstallerProcess"/>). It has no
/// window. It takes the place of the running instance, so a start meanwhile hands over to it as to the app; replaces the exe;
/// starts the new version and watches it; and puts the old one back when two starts were seen to fail. Whatever stops it
/// before the exe is replaced, it starts the old version again, which says why.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class UpdateInstaller
{
    // One failure may be the computer's.
    private const int Starts = 2;

    // What Windows ends a process with, or does not let it begin with, as the person signs out. Neither is the version's.
    private const int EndedByWindows = 0x40010004;
    private const int NotBegun = unchecked((int)0xC0000142);

    // How often what gives no signal is looked at.
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(50);

    private readonly string _exe;
    private readonly string _program;
    private readonly string _settings;
    private readonly string _identity;
    private readonly Action<string>? _done;
    private readonly Action<string> _tell;
    private readonly SwapFile _file;
    private readonly List<string> _clicks = [];

    /// <param name="exe">The running exe: the new version's, in its folder.</param>
    /// <param name="settings">The settings file.</param>
    /// <param name="identity">The single instance's identity.</param>
    /// <param name="tell">Shows the person a text when no version can.</param>
    /// <param name="done">Told after each change; the tests cut the process there.</param>
    public UpdateInstaller(string exe, string settings, string identity, Action<string> tell, Action<string>? done = null)
    {
        _exe = exe;
        _program = Path.GetDirectoryName(Path.GetDirectoryName(exe)) ?? string.Empty;
        _settings = settings;
        _identity = identity;
        _tell = tell;
        _done = done;
        _file = new SwapFile(_program);
    }

    private enum Watched
    {
        Works,
        Failed,

        /// <summary>It was closed, or Windows ends: nothing is known, and the next start is watched again.</summary>
        Unknown,
    }

    /// <summary>How long it waits for the app to close and for its exe to be free.</summary>
    public TimeSpan CloseLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long the new version has to show that it works: a scanner reads all of a new program at its first start.</summary>
    public TimeSpan StartLimit { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>The event that a new version sets when it works. It exists while an installer watches.</summary>
    public static string WorksName(string identity) => $@"Local\{identity}.Works";

    /// <summary>
    /// Says that it is ready, waits for the app's word and its end, and does what is left to do. The exit code is for the tests:
    /// 1 when there was nothing to do.
    /// </summary>
    public int Run(TextReader input, TextWriter output)
    {
        // Looked at before the lock is taken: by hand, the exe may lie anywhere.
        if (Wanted() is null)
        {
            return 1;
        }

        using var held = _file.TryHold();
        if (held is null || Wanted() is not { } state)
        {
            return 1;
        }

        output.WriteLine(InstallerProcess.Ready);
        output.Flush();
        if (input.ReadLine() != InstallerProcess.Go)
        {
            return 1;
        }

        // The input ends when the process that holds its other end does.
        var isClosed = Task.Run(input.ReadToEnd).Wait(CloseLimit);
        using (var instance = isClosed ? Claim() : null)
        {
            if (instance is null)
            {
                if (state.Step == SwapStep.Prepared)
                {
                    End(state, SwapOutcome.InUse);
                }
            }
            else
            {
                instance.Attach(KeepClick);
                state = state.Step == SwapStep.Prepared ? Exchange(state) : state;
            }

            if (instance is null || state.Step is not (SwapStep.Replacing or SwapStep.PuttingBack))
            {
                instance?.Dispose();
                StartApp()?.Dispose();
                GiveClicks();
                return 0;
            }
        }

        var seen = state.Step == SwapStep.PuttingBack ? Watched.Failed : Watch();
        if (seen == Watched.Works || (seen == Watched.Failed && PutBack(state)))
        {
            GiveClicks();
        }

        return 0;
    }

    private SwapState? Wanted() =>
        _file.Read() is { Step: SwapStep.Prepared or SwapStep.Replacing or SwapStep.PuttingBack } state
        && string.Equals(Path.Combine(_program, AppFiles.FolderOf(state.To), AppFiles.Exe), _exe, StringComparison.OrdinalIgnoreCase)
            ? state
            : null;

    private void KeepClick(InstanceRequest request)
    {
        if (request.ClickArguments is { } click)
        {
            lock (_clicks)
            {
                _clicks.Add(click);
            }

            _done?.Invoke("took a click");
        }
    }

    // Replacing: the new exe is in its place. Ended: the old one was never touched.
    private SwapState Exchange(SwapState state)
    {
        var files = new ProgramFiles(_program, state, _done);
        try
        {
            if (!files.IsFree(CloseLimit))
            {
                return End(state, SwapOutcome.InUse);
            }

            files.Bring();
            state = state with { Step = SwapStep.Replacing, HasSettings = new SettingsCopy(_settings).Keep() };
            _done?.Invoke("copied the settings");
            _file.Write(state);
            _done?.Invoke("replacing");
            files.Place();
            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return End(state, SwapOutcome.NotWritten);
        }
    }

    private SwapState End(SwapState state, SwapOutcome outcome)
    {
        state = state with { Step = SwapStep.Ended, Outcome = outcome };
        // When the disk refuses this too, the old version's start finds what it says now, and ends it.
        Try(() => _file.Write(state));
        _done?.Invoke("ended");
        return state;
    }

    private Watched Watch()
    {
        using var works = new EventWaitHandle(false, EventResetMode.ManualReset, WorksName(_identity));
        var seen = Watched.Failed;
        for (var i = 0; i < Starts && seen == Watched.Failed; i++)
        {
            using var started = StartApp();
            seen = started is null ? Watched.Failed : Watch(started, works);
        }

        if (seen == Watched.Works && _file.Read() is { Step: SwapStep.Replacing } state)
        {
            Try(() =>
            {
                _file.Write(state with { Step = SwapStep.Installed });
                _done?.Invoke("confirmed");
                if (state.HasSettings)
                {
                    new SettingsCopy(_settings).Delete();
                }
            });
        }

        return seen;
    }

    private Watched Watch(Process started, EventWaitHandle works)
    {
        // One that closed without an error was closed by the person, or handed over to another start that was faster.
        var seen = WaitFor<object>(
            () => works.WaitOne(0) ? Watched.Works
                : !started.HasExited ? null
                : started.ExitCode is EndedByWindows or NotBegun || IsWindowsEnding() ? Watched.Unknown
                : started.ExitCode != 0 ? Watched.Failed
                : IsRunning() ? null : Watched.Unknown,
            StartLimit);
        if (seen is Watched found)
        {
            return found;
        }

        try
        {
            if (started.HasExited)
            {
                return Watched.Unknown;
            }

            started.Kill();
            started.WaitForExit();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // It closed by itself.
        }

        return works.WaitOne(0) ? Watched.Works : Watched.Failed;
    }

    // The exe is touched only once the disk says so: a cut after it must not be read as a new version that is in place.
    // True when it started the old version.
    private bool PutBack(SwapState state)
    {
        using (var instance = Claim())
        {
            if (instance is null || _file.Read() is not { Step: SwapStep.Replacing or SwapStep.PuttingBack })
            {
                // Somebody started it, or it was seen to work from another session.
                return false;
            }

            instance.Attach(KeepClick);
            var files = new ProgramFiles(_program, state, _done);
            state = state with { Step = SwapStep.PuttingBack };
            try
            {
                if (!files.HasOld || !files.IsFree(CloseLimit))
                {
                    throw new IOException("There is nothing to put back, or no place for it.");
                }

                _file.Write(state);
                _done?.Invoke("decided to put back");
                files.PutBack();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Try(() => _file.Write(state with { Step = SwapStep.Replacing }));
                _tell($"DevOpsDeck {state.To} does not start on this computer, and {state.From} could not be put back. Get DevOpsDeck from its releases page on GitHub and unpack it into a new folder.");
                return false;
            }

            Try(() =>
            {
                if (state.HasSettings)
                {
                    new SettingsCopy(_settings).PutBack();
                    _done?.Invoke("put back the settings");
                }

                End(state, SwapOutcome.DidNotStart);
            });
        }

        using var started = StartApp();
        return started is not null;
    }

    private Process? StartApp()
    {
        InstanceHandOver.LetOthersComeForward();
        try
        {
            return Process.Start(new ProcessStartInfo(Path.Combine(_program, AppFiles.Exe), AppStart.AtAbout) { UseShellExecute = false, WorkingDirectory = _program });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    // A click on a notification meanwhile opens in the version that stays. Not earlier: one that fails would take it along.
    private void GiveClicks()
    {
        string[] clicks;
        lock (_clicks)
        {
            clicks = [.. _clicks];
        }

        foreach (var message in clicks.Select(InstanceMessage.Open).OfType<string>())
        {
            if (!SingleInstance.Send(_identity, message, CloseLimit))
            {
                // Nobody is there any more.
                return;
            }
        }
    }

    private SingleInstance? Claim() => WaitFor(() => SingleInstance.TryClaim(_identity), CloseLimit);

    private bool IsRunning()
    {
        using var free = SingleInstance.TryClaim(_identity);
        return free is null;
    }

    // The time this process was awake: a computer that slept meanwhile has not waited.
    private static T? WaitFor<T>(Func<T?> look, TimeSpan limit)
        where T : class
    {
        var (waited, last) = (0L, Environment.TickCount64);
        while (true)
        {
            if (look() is { } found)
            {
                return found;
            }

            if (waited >= limit.TotalMilliseconds)
            {
                return null;
            }

            Thread.Sleep(_pause);
            var now = Environment.TickCount64;
            waited += Math.Min(now - last, 1000);
            last = now;
        }
    }

    // What the disk refuses now is done by whichever version starts next.
    private static void Try(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // SM_SHUTTINGDOWN: Windows ends the session, and with it whatever runs or starts.
    private static bool IsWindowsEnding() => GetSystemMetrics(0x2000) != 0;

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
}
