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

    // What Windows says of a file that another program holds.
    private const int AccessDenied = 5;
    private const int SharingViolation = 32;
    private const int LockViolation = 33;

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

        /// <summary>It gave way to another start, which runs now.</summary>
        HandedOver,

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

        bool startsOld;
        string? problem;
        using (var held = _file.TryHold())
        {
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
            foreach (var line in isClosed ? rest.Result.Split('\n') : [])
            {
                if (InstanceMessage.TryParse(line.TrimEnd('\r'), out var asked))
                {
                    KeepClick(asked);
                }
            }

            (startsOld, problem) = Work(state, isClosed);
        }

        // Nothing is held from here on. The old version can note an end that the disk refused before, and while a text is open,
        // a start or a click is not taken by a process that opens nothing.
        if (startsOld)
        {
            using var old = StartApp();
            problem = old is null ? $"DevOpsDeck could not be started: its file is gone or blocked, perhaps by a virus scanner. {Download}" : null;
        }

        if (problem is not null)
        {
            _tell(problem);
        }

        if (problem is null ? startsOld : SingleInstance.IsHeld(_identity))
        {
            GiveClicks(CloseLimit);
        }

        return 0;
    }

    // Whether the app is to be started now, and what the person has to be told without it.
    private (bool StartsOld, string? Problem) Work(SwapState state, bool isClosed)
    {
        using (var instance = isClosed ? Claim() : null)
        {
            if (instance is null)
            {
                if (state.Step == SwapStep.Prepared)
                {
                    End(state, SwapOutcome.InUse);
                }

                return (true, null);
            }

            instance.Attach(KeepClick);
            state = state.Step == SwapStep.Prepared ? Exchange(state) : state;
            if (state.Step is not (SwapStep.Replacing or SwapStep.PuttingBack))
            {
                return (true, null);
            }
        }

        while (state.Step == SwapStep.PuttingBack || Watch() == Watched.Failed)
        {
            if (PutBack(state) is { } end)
            {
                return end;
            }

            if (state.Step == SwapStep.PuttingBack)
            {
                // The next start finishes it.
                GiveClicks(CloseLimit);
                break;
            }
        }

        return (false, null);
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
            var hasSettings = false;
            if (!Try(() => hasSettings = new SettingsCopy(_settings).Keep()))
            {
                return Refuse(SwapOutcome.SettingsNotCopied);
            }

            state = state with { Step = SwapStep.Replacing, HasSettings = hasSettings };
            _done?.Invoke("copied the settings");
            _file.Write(state);
            _done?.Invoke("replacing");
            files.Place();
            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse(SwapOutcome.NotWritten);
        }

        SwapState Refuse(SwapOutcome outcome)
        {
            if (!files.HasExe && files.HasOld)
            {
                _ = Try(files.PutBack);
            }

            return End(state, outcome);
        }
    }

    private SwapState End(SwapState state, SwapOutcome outcome)
    {
        state = state with { Step = SwapStep.Ended, Outcome = outcome };
        // When the disk refuses this too, the old version's start finds what it says now, and ends it.
        _ = Try(() => _file.Write(state));
        _done?.Invoke("ended");
        if (state is { HasSettings: true, HasNewSettings: false })
        {
            _ = Try(new SettingsCopy(_settings).Delete);
        }

        return state;
    }

    private Watched Watch()
    {
        using var works = new EventWaitHandle(false, EventResetMode.ManualReset, UpdateStart.WorksName(_identity));
        var seen = Watched.Failed;
        for (var failures = 0; seen == Watched.Failed; failures++)
        {
            // The person may have started it meanwhile: that start is watched like one of the installer's own.
            var app = Running() ?? (failures < Starts ? StartApp() : null);
            if (app is null && failures >= Starts)
            {
                break;
            }

            // One that handed over to a start that was faster is not the one to look at.
            seen = Watched.HandedOver;
            while (seen == Watched.HandedOver)
            {
                using (app)
                {
                    seen = app is null ? Watched.Failed : Watch(app, works);
                }

                app = seen == Watched.HandedOver ? Running() : null;
                if (seen == Watched.HandedOver && app is null)
                {
                    seen = Watched.Unknown;
                }
            }
        }

        if (seen == Watched.Works && Read() is { Step: SwapStep.Replacing } state)
        {
            _ = Try(() =>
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

    private Watched Watch(Process app, EventWaitHandle works)
    {
        try
        {
            var isOpen = false;
            var seen = WaitFor<object>(() => (isOpen = HasOpened(app)) ? Watched.Opened : Ended(), StartLimit);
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

            // Never one whose window is there: the person is using it.
            if (app.HasExited || HasOpened(app))
            {
                return Watched.Unknown;
            }

            app.Kill();
            app.WaitForExit();
            return Watched.Failed;

            // How it ended; null while it runs.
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

                // Without an error it was closed by the person: with its window open it had worked until then.
                return app.ExitCode != 0 ? Watched.Failed
                    : isOpen ? Watched.Works
                    : !SingleInstance.IsHeld(_identity) ? Watched.Unknown
                    : IsThere() ? Watched.HandedOver : null;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // It closed by itself.
            return Watched.Unknown;
        }
    }

    private bool HasOpened(Process app)
    {
        if (!EventWaitHandle.TryOpenExisting(UpdateStart.OpenedName(_identity, app.Id), out var opened))
        {
            return false;
        }

        opened.Dispose();
        return true;
    }

    private bool IsThere()
    {
        using var other = Running();
        return other is not null;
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

    // The exe is touched only once the disk says so: a cut after it must not be read as a new version that is in place. The
    // settings go first: once the old exe is there, they are the old version's, and no later step may write over them.
    // Null when this version was started once more meanwhile: that start is to be watched too.
    private (bool StartsOld, string? Problem)? PutBack(SwapState state)
    {
        var problem = $"DevOpsDeck {state.To} fails on this computer, and {state.From} could not be put back. {Download}";
        using var instance = Claim();
        if (instance is null)
        {
            // Not one of this folder: it may stay open for days, and the next start here finishes this.
            using var again = Running();
            return again is not null ? null
                : (false, $"DevOpsDeck {state.To} fails on this computer, and another DevOpsDeck is open. Close that one and start this one again: {state.From} then comes back.");
        }

        instance.Attach(KeepClick);
        var now = Read();
        if (now?.Step == SwapStep.Installed || !_file.Exists)
        {
            // It was seen to work from another session of Windows.
            return (false, null);
        }

        if (now is not { Step: SwapStep.Replacing or SwapStep.PuttingBack })
        {
            // The disk does not say.
            return (false, problem);
        }

        state = now with { Step = SwapStep.PuttingBack };
        var files = new ProgramFiles(_program, state, _done);
        var settings = new SettingsCopy(_settings);
        try
        {
            if (!files.HasOld || !files.IsFree(CloseLimit))
            {
                return (false, problem);
            }

            _file.Write(state);
            _done?.Invoke("decided to put back");
            if (state.HasSettings)
            {
                state = state with { HasNewSettings = !Try(settings.PutBack) };
                _done?.Invoke("put back the settings");
                if (state.HasNewSettings)
                {
                    _ = Try(() => _file.Write(state));
                }
            }

            files.PutBack();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The new version stays, and with it what it knows as its settings.
            _ = Try(settings.TakeBack);
            _ = Try(() => _file.Write(state with { Step = SwapStep.Replacing, HasNewSettings = false }));
            return (false, problem);
        }

        End(state, SwapOutcome.DidNotStart);
        return (true, null);
    }

    // One that is held for a moment, as a scanner does with each new program, is tried again.
    private Process? StartApp()
    {
        InstanceHandOver.LetOthersComeForward();
        return WaitFor(Start, DiskRetry.Limit) as Process;

        object? Start()
        {
            try
            {
                return Process.Start(new ProcessStartInfo(Path.Combine(_program, AppFiles.Exe), AppStart.AtAbout) { UseShellExecute = false, WorkingDirectory = _program });
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode is AccessDenied or SharingViolation or LockViolation)
            {
                return null;
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
            {
                return ex;
            }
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
        var awake = new AwakeTime(Environment.TickCount64);
        while (true)
        {
            if (look() is { } found)
            {
                return found;
            }

            if (awake.Passed >= limit)
            {
                return null;
            }

            Thread.Sleep(_pause);
            _ = awake.Look(Environment.TickCount64);
        }
    }

    // What the disk refuses now is done by whichever version starts next. False when it did.
    private static bool Try(Action change)
    {
        try
        {
            change();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // SM_SHUTTINGDOWN: Windows ends the session, and with it whatever runs or starts.
    private static bool IsWindowsEnding() => GetSystemMetrics(0x2000) != 0;

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
}
