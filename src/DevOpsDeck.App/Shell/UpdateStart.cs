using System.Runtime.Versioning;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What a start of the app does about an update that is under way or was cut short. The exe that runs always has its own files,
/// so there is nothing to repair: the old version notes that it is over, and a new one that has not shown yet that it works
/// gives way to the installer, which starts and watches it. Nearly every start finds nothing, for one look at the disk.
/// </summary>
/// <param name="program">The folder of the running exe.</param>
/// <param name="version">Its version.</param>
/// <param name="settings">The settings file.</param>
/// <param name="identity">The single instance's identity.</param>
/// <param name="asked">Takes what this start was asked for, to give it to the installer; nothing is taken from anybody after it.</param>
/// <param name="done">Told after each change; the tests cut the process there.</param>
internal sealed class UpdateStart(string program, string version, string settings, string identity, Func<IReadOnlyList<string>> asked, Action<string>? done = null)
{
    // Long for a scanner, short for a person who waits for a window.
    private static readonly TimeSpan _readLimit = TimeSpan.FromSeconds(2);

    private readonly SwapFile _file = new(program);

    // Goes with this process, so it speaks for no other one.
    private EventWaitHandle? _opened;

    /// <summary>Whether this version has not shown yet that it works: <see cref="Confirm"/> says it.</summary>
    public bool IsFirst { get; private set; }

    /// <summary>
    /// Whether to say that the window has opened, and later that this version works: also when the state is there and could not
    /// be read, as an installer may be watching all the same.
    /// </summary>
    public bool IsWatched { get; private set; }

    /// <summary>The event that a process of a new version makes once its window has opened. It exists for as long as the process.</summary>
    public static string OpenedName(string identity, int process) => $@"Local\{identity}.Opened.{process}";

    /// <summary>The event that it sets once it has run for a while after that. It exists while an installer watches.</summary>
    public static string WorksName(string identity) => $@"Local\{identity}.Works";

    /// <summary>Whether to go on starting; false when the installer starts the app instead, once this process is gone.</summary>
    /// <param name="isOnly">Whether this process is the one running instance.</param>
    public bool GoesOn(bool isOnly)
    {
        if (!_file.Exists)
        {
            return true;
        }

        IsWatched = true;
        try
        {
            if (_file.Read(_readLimit) is not { } state)
            {
                IsWatched = false;
                return true;
            }

            IsWatched = IsFirst = IsNew(state);
            if (!isOnly)
            {
                return true;
            }

            using (var held = _file.TryHold())
            {
                // Held: the installer started this process, or works for another session. It sees to the rest.
                if (held is null || _file.Read(_readLimit) is not { } now)
                {
                    return true;
                }

                if (version == now.From)
                {
                    Conclude(now);
                }
            }

            return !IsFirst || InstallerProcess.StartAsync(program, version, CancellationToken.None).GetAwaiter().GetResult() is not { } installer || !installer.LetGo(asked());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start tries again. This one has all its files.
            return true;
        }
    }

    /// <summary>The window has opened and its thread answers: from now on the installer does not end this process.</summary>
    [SupportedOSPlatform("windows")]
    public void Opened() => _opened ??= new EventWaitHandle(true, EventResetMode.ManualReset, OpenedName(identity, Environment.ProcessId));

    /// <summary>This version has run for a while with its window: it stays. False when there was nothing to say it of after all.</summary>
    [SupportedOSPlatform("windows")]
    public bool Confirm()
    {
        IsFirst = IsWatched = false;
        if (Say(WorksName(identity)))
        {
            return true;
        }

        // Nobody watches: this session has no installer.
        if (_file.Read() is not { } state || !IsNew(state))
        {
            return false;
        }

        _file.Write(state with { Step = SwapStep.Installed });
        done?.Invoke("confirmed");
        if (state.HasSettings)
        {
            new SettingsCopy(settings).Delete();
        }

        return true;
    }

    private bool IsNew(SwapState state) => version == state.To && state is { IsKnown: true, Step: SwapStep.Replacing or SwapStep.PuttingBack };

    [SupportedOSPlatform("windows")]
    private static bool Say(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var said))
        {
            return false;
        }

        using (said)
        {
            return said.Set();
        }
    }

    // This is the old version, so the new exe is not in its place, or no longer.
    private void Conclude(SwapState state)
    {
        SwapOutcome? outcome = !state.IsKnown ? null : state.Step switch
        {
            // The app itself was cut off: the person sees that it closed.
            SwapStep.Unpacking => SwapOutcome.Cancelled,
            SwapStep.Prepared or SwapStep.Replacing => SwapOutcome.None,
            SwapStep.PuttingBack => SwapOutcome.DidNotStart,
            SwapStep.Unknown or SwapStep.Installed or SwapStep.Ended => null,
        };
        if (outcome is not { } reason)
        {
            return;
        }

        // The settings came back before the exe did. From here on they are this version's, and the copy is too old for them.
        _file.Write(state with { Step = SwapStep.Ended, Outcome = reason });
        done?.Invoke("ended");
        if (state is { HasSettings: true, HasNewSettings: false })
        {
            new SettingsCopy(settings).Delete();
        }
    }
}
