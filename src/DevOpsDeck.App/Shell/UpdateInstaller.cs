using System.ComponentModel;
using System.Diagnostics;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The exchange of the program's files, by the new version's own exe, started from the folder it was unpacked into
/// (<see cref="Argument"/>). It has no window. It takes the place of the running instance, so a start meanwhile hands over to
/// it as to the app; replaces the files; starts the new version; and puts the old one back when that does not get to its
/// first frame. <see cref="UpdateStart"/> goes on wherever this is cut short.
/// </summary>
internal sealed class UpdateInstaller
{
    /// <summary>Only the app starts itself with it. By hand it does nothing: it does what <see cref="SwapFile"/> says, or nothing.</summary>
    public const string Argument = "--install-update";

    /// <summary>What the app is started with afterwards: Settings › About, where the update was asked for.</summary>
    public static readonly IReadOnlyList<string> Arguments = [AppArguments.ViewArgument, MainWindowViewModel.SettingsPage, AppArguments.ActionArgument, "tab:about"];

    // How often what gives no signal is looked at.
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(50);

    private readonly string _updates;
    private readonly string _settings;
    private readonly string _identity;
    private readonly Action<string>? _done;
    private readonly SwapFile _file;
    private readonly List<string> _clicks = [];

    /// <param name="updates">The updates' folder.</param>
    /// <param name="settings">The settings file.</param>
    /// <param name="identity">The single instance's identity.</param>
    /// <param name="done">Told after each change; the tests cut the process there.</param>
    public UpdateInstaller(string updates, string settings, string identity, Action<string>? done = null)
    {
        _updates = updates;
        _settings = settings;
        _identity = identity;
        _done = done;
        _file = new SwapFile(updates);
    }

    /// <summary>How long it waits for the app to close and for its files to be free.</summary>
    public TimeSpan CloseLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long the new version has until its first frame: a scanner reads all of a new program at its first start.</summary>
    public TimeSpan StartLimit { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Starts the installer of the exchange in <paramref name="updates"/>; false when there is none that can start.</summary>
    public static bool Launch(string updates) =>
        new SwapFile(updates).Read() is { } state
        && Start(Path.Combine(updates, state.Next, SwapState.Exe), updates, [Argument]) is { } process
        && Forget(process);

    /// <summary>Does what is left to do. The exit code is for the tests: 0 when a version was started or needs no start.</summary>
    /// <param name="exe">The running exe.</param>
    public int Run(string exe)
    {
        if (Claimed(exe) is not var (state, instance))
        {
            return 1;
        }

        using (instance)
        {
            instance.Attach(request =>
            {
                if (request.ClickArguments is { } click)
                {
                    lock (_clicks)
                    {
                        _clicks.Add(click);
                    }
                }
            });
            if (state.Step == SwapStep.PuttingBack)
            {
                if (!PutBack(state))
                {
                    return 1;
                }
            }
            else
            {
                Exchange(ref state);
            }
        }

        if (state.Step != SwapStep.Placed)
        {
            // The old version, as it was or put back.
            StartApp(state);
            return 0;
        }

        using var started = StartApp(state);
        return started is not null && ReachesFirstFrame(started) ? 0 : PutBackAndStart();
    }

    // The state is read again once the app has closed: a start in between may have cleaned up.
    private (SwapState State, SingleInstance Instance)? Claimed(string exe)
    {
        if (Wanted(exe) is null || WaitFor(() => SingleInstance.TryClaim(_identity), CloseLimit) is not { } instance)
        {
            return null;
        }

        if (Wanted(exe) is { } state)
        {
            return (state, instance);
        }

        instance.Dispose();
        return null;
    }

    private SwapState? Wanted(string exe) =>
        _file.Read() is { Step: SwapStep.Prepared or SwapStep.PuttingBack } state
        && string.Equals(Path.Combine(_updates, state.Next, SwapState.Exe), exe, StringComparison.OrdinalIgnoreCase)
            ? state
            : null;

    // The step is Placed when all files are the new version's; else the old version is as it was, and the disk says why.
    private void Exchange(ref SwapState state)
    {
        var files = new ProgramFiles(state, _updates, _done);
        try
        {
            if (!files.IsFree(CloseLimit))
            {
                End(state, SwapOutcome.InUse);
                return;
            }

            state = state with { Added = files.Keep() };
            files = new ProgramFiles(state, _updates, _done);
            files.Bring();
            state = state with { Step = SwapStep.Replacing };
            _file.Write(state);
            _done?.Invoke("replacing");
            files.Place();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GiveUp(files, state);
            return;
        }

        var placed = state = state with { Step = SwapStep.Placed };
        Try(() => _file.Write(placed));
        _done?.Invoke("placed");
    }

    // The exe goes last, so it is still the old one. What fails here too is tried again by the old version's start.
    private void GiveUp(ProgramFiles files, SwapState state) => Try(() =>
    {
        if (_file.Read() is { Step: SwapStep.Replacing })
        {
            files.Repair();
            End(state, SwapOutcome.NotWritten);
        }
        else
        {
            End(state, SwapOutcome.NotWritten);
            files.DeleteBrought();
        }
    });

    private int PutBackAndStart()
    {
        if (_file.Read() is not { } state)
        {
            // It got there at the last moment.
            return 0;
        }

        state = state with { Step = SwapStep.PuttingBack };
        Try(() => _file.Write(state));
        _done?.Invoke("decided to put back");
        using (WaitFor(() => SingleInstance.TryClaim(_identity), CloseLimit))
        {
            if (!PutBack(state))
            {
                return 1;
            }
        }

        StartApp(state);
        return 0;
    }

    // False when the old exe did not get to its place (a full disk): the new version is whole then, and its next start is a
    // first one again, so it is seen rather than put back for ever. What fails after the exe, the old version does as it starts.
    private bool PutBack(SwapState state)
    {
        var files = new ProgramFiles(state, _updates, _done);
        try
        {
            files.PutBackExe();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Try(() => _file.Write(state with { Step = SwapStep.Placed, IsTried = false }));
            return false;
        }

        Try(() =>
        {
            files.Repair();
            if (state.HasSettings)
            {
                new SettingsCopy(_settings).PutBack();
                _done?.Invoke("put back the settings");
            }

            End(state, SwapOutcome.DidNotStart);
        });
        return true;
    }

    private void End(SwapState state, SwapOutcome outcome)
    {
        _file.Write(state with { Step = SwapStep.Ended, Outcome = outcome });
        _done?.Invoke("ended");
    }

    private Process? StartApp(SwapState state)
    {
        InstanceHandOver.LetOthersComeForward();
        var process = Start(Path.Combine(state.Program, SwapState.Exe), state.Program, Arguments);
        string[] clicks;
        lock (_clicks)
        {
            clicks = [.. _clicks];
            _clicks.Clear();
        }

        // A click on a notification meanwhile opens in the version that runs now.
        foreach (var message in process is null ? [] : clicks.Select(InstanceMessage.Open).OfType<string>())
        {
            _ = SingleInstance.Send(_identity, message, CloseLimit);
        }

        return process;
    }

    // It deletes the state when it has drawn its first frame. One that closed without an error handed over to another start
    // that was faster: that one is waited for, or, when nothing was tried, the next start is the first.
    private bool ReachesFirstFrame(Process started)
    {
        var ended = WaitFor(() => !_file.Exists ? "there" : started.HasExited && (started.ExitCode != 0 || !IsRunning()) ? "closed" : null, StartLimit);
        if (ended is null)
        {
            try
            {
                started.Kill();
                started.WaitForExit();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // It closed by itself.
            }
        }

        return !_file.Exists || (ended == "closed" && started.ExitCode == 0 && _file.Read() is { IsTried: false });
    }

    private bool IsRunning()
    {
        using var free = SingleInstance.TryClaim(_identity);
        return free is null;
    }

    private static Process? Start(string exe, string folder, IReadOnlyList<string> arguments)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, WorkingDirectory = folder });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool Forget(Process process)
    {
        process.Dispose();
        return true;
    }

    private static T? WaitFor<T>(Func<T?> look, TimeSpan limit)
        where T : class
    {
        var started = Environment.TickCount64;
        while (true)
        {
            if (look() is { } found)
            {
                return found;
            }

            if (Environment.TickCount64 - started >= limit.TotalMilliseconds)
            {
                return null;
            }

            Thread.Sleep(_pause);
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
}
