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

    private const string Download = "Get DevOpsDeck from its releases page on GitHub and unpack it into a new folder.";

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
        /// <summary>Its window has opened: it is in use, and only its own end can tell now that it fails.</summary>
        Opened,

        Works,
        Failed,

        /// <summary>It was closed, or Windows ends: nothing is known, and the next start is watched again.</summary>
        Unknown,
    }

    /// <summary>How long it waits for the app to close and for its exe to be free.</summary>
    public TimeSpan CloseLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long the new version has to open its window: a scanner reads all of a new program at its first start.</summary>
    public TimeSpan StartLimit { get; init; } = TimeSpan.FromMinutes(2);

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
        var rest = Task.Run(input.ReadToEnd);
        var isClosed = rest.Wait(CloseLimit);
        if (isClosed && InstanceMessage.TryParse(rest.Result.TrimEnd('\r', '\n'), out var asked))
        {
            KeepClick(asked);
        }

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
                using var old = StartApp();
                if (old is null)
                {
                    _tell($"DevOpsDeck could not be started: its file is gone or blocked, perhaps by a virus scanner. {Download}");
                }

                GiveClicks(CloseLimit);
                return 0;
            }
        }

        var seen = state.Step == SwapStep.PuttingBack ? Watched.Failed : Watch();
        if (seen == Watched.Failed && PutBack(state))
        {
            GiveClicks(CloseLimit);
        }

        return 0;
    }

    private SwapState? Wanted() =>
        Read() is { IsKnown: true, Step: SwapStep.Prepared or SwapStep.Replacing or SwapStep.PuttingBack } state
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
            if (!files.HasExe && files.HasOld)
            {
                Try(files.PutBack);
            }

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
        using var opened = new EventWaitHandle(false, EventResetMode.ManualReset, UpdateStart.OpenedName(_identity));
        using var works = new EventWaitHandle(false, EventResetMode.ManualReset, UpdateStart.WorksName(_identity));
        var seen = Watched.Failed;
        for (var failures = 0; seen == Watched.Failed; failures++)
        {
            // The person may have started it meanwhile: that start is watched like one of the installer's own.
            var app = Running();
            if (app is null)
            {
                if (failures >= Starts)
                {
                    break;
                }

                opened.Reset();
                app = StartApp();
            }

            seen = app is null ? Watched.Failed : Watch(app, opened, works);
        }

        if (seen == Watched.Works && Read() is { Step: SwapStep.Replacing } state)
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

    private Watched Watch(Process app, EventWaitHandle opened, EventWaitHandle works)
    {
        try
        {
            var seen = WaitFor<object>(() => opened.WaitOne(0) ? Watched.Opened : Ended(), StartLimit);
            if (seen is Watched.Opened)
            {
                // A click must not wait for the rest. When this version fails yet, the one that stays gets it too.
                GiveClicks(SingleInstance.SendTimeout);
                seen = WaitFor<object>(() => works.WaitOne(0) ? Watched.Works : Ended(), TimeSpan.MaxValue);
            }

            if (seen is Watched found)
            {
                return found;
            }

            if (app.HasExited)
            {
                return Watched.Unknown;
            }

            // Never one whose window is there: the person is using it.
            if (opened.WaitOne(0))
            {
                return Watched.Unknown;
            }

            app.Kill();
            app.WaitForExit();
            return Watched.Failed;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // It closed by itself.
            return Watched.Unknown;
        }
        finally
        {
            app.Dispose();
        }

        // How it ended; null while it, or another start that it handed over to, still runs.
        object? Ended()
        {
            if (!app.HasExited)
            {
                return null;
            }

            if (works.WaitOne(0))
            {
                return Watched.Works;
            }

            if (app.ExitCode is EndedByWindows or NotBegun || IsWindowsEnding())
            {
                return Watched.Unknown;
            }

            if (app.ExitCode != 0)
            {
                return Watched.Failed;
            }

            if (!SingleInstance.IsHeld(_identity))
            {
                // Without an error it was closed by the person. With its window open it had worked until then.
                return opened.WaitOne(0) ? Watched.Works : Watched.Unknown;
            }

            if (Running() is { } other)
            {
                app.Dispose();
                app = other;
            }

            return null;
        }
    }

    // The app from its place, in this Windows session, whoever started it.
    private Process? Running()
    {
        if (!SingleInstance.IsHeld(_identity))
        {
            return null;
        }

        using var me = Process.GetCurrentProcess();
        Process? found = null;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppFiles.Exe)))
        {
            if (found is null && IsApp(process, me.SessionId))
            {
                found = process;
            }
            else
            {
                process.Dispose();
            }
        }

        return found;
    }

    private bool IsApp(Process process, int session)
    {
        try
        {
            // With its handle open, its exit code can be read once it is gone.
            return process.SessionId == session
                && string.Equals(process.MainModule?.FileName, Path.Combine(_program, AppFiles.Exe), StringComparison.OrdinalIgnoreCase)
                && !process.SafeHandle.IsInvalid;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Gone meanwhile, or another person's.
            return false;
        }
    }

    // The exe is touched only once the disk says so: a cut after it must not be read as a new version that is in place.
    // True when it started the old version.
    private bool PutBack(SwapState state)
    {
        using (var instance = Claim())
        {
            if (instance is null || Read() is not { Step: SwapStep.Replacing or SwapStep.PuttingBack })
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
                _tell($"DevOpsDeck {state.To} fails on this computer, and {state.From} could not be put back. {Download}");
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
    private void GiveClicks(TimeSpan limit)
    {
        string[] clicks;
        lock (_clicks)
        {
            clicks = [.. _clicks];
        }

        foreach (var message in clicks.Select(InstanceMessage.Open).OfType<string>())
        {
            if (!SingleInstance.Send(_identity, message, limit))
            {
                // Nobody is there any more.
                return;
            }
        }
    }

    private SingleInstance? Claim() => WaitFor(() => SingleInstance.TryClaim(_identity), CloseLimit);

    // Null too when the disk does not give it: then nothing is done on a guess.
    private SwapState? Read()
    {
        try
        {
            return _file.Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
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
