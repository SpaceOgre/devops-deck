using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What a start of the app does about an exchange of its files that is under way or was cut short, before it loads anything
/// from its folder. Nearly every start finds none, which costs one look at the disk.
/// </summary>
/// <param name="updates">The updates' folder.</param>
/// <param name="settings">The settings file.</param>
/// <param name="program">The folder of the running exe.</param>
/// <param name="version">Its version.</param>
/// <param name="done">Told after each change; the tests cut the process there.</param>
internal sealed class UpdateStart(string updates, string settings, string program, string version, Action<string>? done = null)
{
    private readonly SwapFile _file = new(updates);
    private readonly SettingsCopy _settings = new(settings);

    /// <summary>Whether this is the new version's first start: <see cref="Confirm"/> ends the exchange.</summary>
    public bool IsFirst { get; private set; }

    /// <summary>Whether to go on starting; false when another process puts the files right, and starts the app then.</summary>
    /// <param name="isOnly">Whether this process is the one running instance.</param>
    public bool GoesOn(bool isOnly)
    {
        if (!_file.Exists || _file.Read() is not { } state || !IsHere(state.Program))
        {
            return true;
        }

        if (!isOnly)
        {
            // Somebody else is at it, or this is a second window: with files that may be mixed it must not start.
            return state.Step is not (SwapStep.Replacing or SwapStep.PuttingBack);
        }

        try
        {
            if (version == state.From)
            {
                GoOnAsOld(state);
                return true;
            }

            return version != state.To || GoOnAsNew(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start tries again. This one may still work: most versions share their other files.
            return true;
        }
    }

    /// <summary>The new version has drawn its first frame: it stays.</summary>
    public void Confirm()
    {
        IsFirst = false;
        _file.Delete();
        done?.Invoke("confirmed");
        _settings.Delete();
    }

    private void GoOnAsOld(SwapState state)
    {
        if (state.Step is SwapStep.Replacing or SwapStep.PuttingBack)
        {
            new ProgramFiles(state, updates, done).Repair();
            if (state is { Step: SwapStep.PuttingBack, HasSettings: true })
            {
                _settings.PutBack();
                done?.Invoke("put back the settings");
            }

            _file.Write(state with { Step = SwapStep.Ended, Outcome = state.Step == SwapStep.PuttingBack ? SwapOutcome.DidNotStart : SwapOutcome.None });
        }
        else if (state.Step == SwapStep.Prepared)
        {
            // Cut short before anything was replaced, or not begun: an installer that still waits begins only after this app.
            new ProgramFiles(state, updates).DeleteBrought();
        }
        else if (state.Step == SwapStep.Placed)
        {
            // Unpacked by hand over the new version.
            _file.Delete();
        }
    }

    // False: it was started before and did not get to its first frame, so the old one is put back.
    private bool GoOnAsNew(SwapState state)
    {
        if (state.Step == SwapStep.PuttingBack || state.IsTried)
        {
            if (!new ProgramFiles(state, updates).HasBefore)
            {
                // Somebody emptied the folder: there is nothing to put back.
                IsFirst = true;
                return true;
            }

            if (state.Step != SwapStep.PuttingBack)
            {
                _file.Write(state with { Step = SwapStep.PuttingBack });
                done?.Invoke("decided to put back");
            }

            // Without an installer there is only this version: when it draws its first frame after all, it stays.
            IsFirst = !UpdateInstaller.Launch(updates);
            return IsFirst;
        }

        if (state.Step is SwapStep.Replacing or SwapStep.Placed)
        {
            var hasSettings = _settings.Keep();
            done?.Invoke("copied the settings");
            _file.Write(state with { Step = SwapStep.Placed, IsTried = true, HasSettings = hasSettings });
            IsFirst = true;
            done?.Invoke("tried");
        }

        return true;
    }

    private bool IsHere(string folder) =>
        string.Equals(Path.TrimEndingDirectorySeparator(folder), Path.TrimEndingDirectorySeparator(program), StringComparison.OrdinalIgnoreCase);
}
