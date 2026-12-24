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
/// <param name="done">Told after each change; the tests cut the process there.</param>
internal sealed class UpdateStart(string program, string version, string settings, string identity, Action<string>? done = null)
{
    private readonly SwapFile _file = new(program);

    /// <summary>Whether this version has not shown yet that it works: <see cref="Confirm"/> says it.</summary>
    public bool IsFirst { get; private set; }

    /// <summary>Whether to go on starting; false when the installer starts the app instead, once this process is gone.</summary>
    /// <param name="isOnly">Whether this process is the one running instance.</param>
    public bool GoesOn(bool isOnly)
    {
        if (!_file.Exists || _file.Read() is not { } state)
        {
            return true;
        }

        IsFirst = version == state.To && state.Step is SwapStep.Replacing or SwapStep.PuttingBack;
        if (!isOnly)
        {
            return true;
        }

        try
        {
            using (var held = _file.TryHold())
            {
                // Held: the installer started this process, or works for another session. It sees to the rest.
                if (held is null || _file.Read() is not { } now)
                {
                    return true;
                }

                if (version == now.From)
                {
                    Conclude(now);
                }
            }

            return !IsFirst || InstallerProcess.StartAsync(program, version, CancellationToken.None).GetAwaiter().GetResult()?.LetGo() != true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start tries again. This one has all its files.
            return true;
        }
    }

    /// <summary>The new version's window has opened and its thread answers: it stays.</summary>
    [SupportedOSPlatform("windows")]
    public void Confirm()
    {
        IsFirst = false;
        if (EventWaitHandle.TryOpenExisting(UpdateInstaller.WorksName(identity), out var works))
        {
            using (works)
            {
                works.Set();
            }

            return;
        }

        // Nobody watches: this session has no installer.
        if (_file.Read() is { Step: SwapStep.Replacing or SwapStep.PuttingBack } state && state.To == version)
        {
            _file.Write(state with { Step = SwapStep.Installed });
            done?.Invoke("confirmed");
        }
    }

    // This is the old version, so the new exe is not in its place, or no longer.
    private void Conclude(SwapState state)
    {
        SwapOutcome? outcome = state.Step switch
        {
            // The app itself was cut off: the person sees that it closed.
            SwapStep.Unpacking => SwapOutcome.Cancelled,
            SwapStep.Prepared or SwapStep.Replacing => SwapOutcome.None,
            SwapStep.PuttingBack => SwapOutcome.DidNotStart,
            _ => null,
        };
        if (outcome is not { } reason)
        {
            return;
        }

        if (state is { Step: SwapStep.PuttingBack, HasSettings: true })
        {
            new SettingsCopy(settings).PutBack();
            done?.Invoke("put back the settings");
        }

        _file.Write(state with { Step = SwapStep.Ended, Outcome = reason });
        done?.Invoke("ended");
    }
}
