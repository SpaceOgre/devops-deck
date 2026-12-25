namespace DevOpsDeck.App.Shared.Updates;

/// <summary>What became of making an update ready to install.</summary>
internal enum PrepareResult
{
    Prepared,

    /// <summary>The app cannot replace its own exe here: the folder's rights, the exe's name or the disk.</summary>
    NotHere,

    /// <summary>Beside the app is a folder with the new version's name that no update made.</summary>
    FolderTaken,

    /// <summary>Another update of this folder is under way, or what one left is still held.</summary>
    InUse,

    /// <summary>The download is not the published one, or is no longer there.</summary>
    Gone,

    /// <summary>The zip is not in the form this version knows.</summary>
    NotReadable,

    /// <summary>It could not be unpacked: no room, most likely.</summary>
    NotSaved,

    /// <summary>The new version was unpacked, and its installer did not start.</summary>
    NoInstaller,
}

/// <summary>
/// The running app's part of an update: it unpacks the checked download beside itself, starts the installer
/// (<c>Shell/UpdateInstaller</c>), gives it the word as it closes, and tells afterwards how it went.
/// </summary>
/// <param name="updates">The updates' folder, which holds the download.</param>
/// <param name="exe">The running exe.</param>
/// <param name="version">Its version.</param>
internal sealed class UpdateSwap(string updates, string exe, string version)
{
    // A person waits for the window.
    private static readonly TimeSpan _untoldLimit = TimeSpan.FromSeconds(1);

    private readonly string _program = Path.GetDirectoryName(exe)!;
    private readonly SwapFile _file = new(Path.GetDirectoryName(exe)!);
    private InstallerProcess? _installer;

    /// <summary>Whether this process is the one running instance: the installer takes its place, so a second one installs nothing.</summary>
    public bool IsOnly { get; init; } = true;

    /// <summary>Starts the installer of a version in the program's folder.</summary>
    internal Func<string, string, CancellationToken, Task<InstallerProcess?>> Launch { get; init; } = InstallerProcess.StartAsync;

    /// <summary>Told after each change; the tests cut the process there.</summary>
    internal Action<string>? Done { get; init; }

    /// <summary>
    /// Checks <paramref name="offer"/>'s download again, unpacks it into the new version's folder and starts the installer,
    /// which waits. What stops it leaves nothing behind.
    /// </summary>
    public async Task<PrepareResult> PrepareAsync(Update offer, CancellationToken cancellationToken)
    {
        Cancel();
        if (!string.Equals(Path.GetFileName(exe), AppFiles.Exe, StringComparison.OrdinalIgnoreCase)
            || !ProgramFiles.IsFolder(Path.Combine(_program, AppFiles.FolderOf(version)))
            || !ProgramFiles.IsSafeDisk(_program) || !ProgramFiles.CanWrite(_program))
        {
            return PrepareResult.NotHere;
        }

        var to = offer.Version.ToString();
        var result = await UnpackAsync(offer, to, cancellationToken);
        if (result != PrepareResult.Prepared)
        {
            return result;
        }

        try
        {
            _installer = await Launch(_program, to, cancellationToken);
        }
        finally
        {
            if (_installer is null)
            {
                Forget();
            }
        }

        return _installer is null ? PrepareResult.NoInstaller : PrepareResult.Prepared;
    }

    /// <summary>The last thing the app does: the installer goes to work. False when it is no longer there.</summary>
    public bool LetGo() => _installer?.LetGo() == true;

    /// <summary>Nothing is installed after all; nothing when nothing was to be.</summary>
    public void Cancel()
    {
        if (_installer is not null)
        {
            _installer.Cancel();
            _installer = null;
            Forget();
        }
    }

    /// <summary>
    /// The update that ended with the version in use and that the person was not told of; null when there is none. It waits a
    /// moment for a scanner that has the file open: only a start after an update finds one.
    /// </summary>
    public SwapState? Untold() =>
        _file.Read(_untoldLimit) is { IsKnown: true, Step: SwapStep.Ended, IsTold: false } state && state.From == version && state.Outcome != SwapOutcome.Cancelled
            ? state
            : null;

    /// <summary>The person has been told of it: it is said no more, and what it left goes.</summary>
    public void Told() => Hold(() =>
    {
        if (Untold() is { } state)
        {
            _file.Write(state with { IsTold = true });
        }

        CleanUpWhenOver();
    });

    /// <summary>
    /// Deletes what an update that is over left; one that is not, or not told of yet, stays as it is. It waits some seconds
    /// for an installer that still closes.
    /// </summary>
    /// <param name="isConfirmed">Whether this version has just shown that it works, which its installer notes now.</param>
    public void CleanUp(bool isConfirmed = false)
    {
        if (_file.Exists && (isConfirmed || _file.Read() is not { IsOver: false }))
        {
            Hold(CleanUpWhenOver);
        }
    }

    private void CleanUpWhenOver()
    {
        if (_file.Read() is not { IsOver: false })
        {
            _ = TryCleanUp();
        }
    }

    private void Hold(Action change)
    {
        IDisposable? held = null;
        DiskRetry.Run(() => held = _file.TryHold() ?? throw new IOException("Another update is under way."));
        using (held)
        {
            change();
        }
    }

    private async Task<PrepareResult> UnpackAsync(Update offer, string to, CancellationToken cancellationToken)
    {
        using var held = _file.TryHold();
        var isBegun = false;
        try
        {
            if (held is null || !TryCleanUp())
            {
                return PrepareResult.InUse;
            }

            var folder = Path.Combine(_program, AppFiles.FolderOf(to));
            if (Path.Exists(folder))
            {
                return PrepareResult.FolderTaken;
            }

            var state = new SwapState(SwapStep.Unpacking, version, to, [.. AppFiles.Libraries, .. AppFiles.Texts], []);
            var isPublished = await UpdateUnpacker.UnpackAsync(Path.Combine(updates, offer.File.Name), offer.File, to, folder, files =>
            {
                state = state with { NewFiles = files };
                _file.Write(state);
                isBegun = true;
                Done?.Invoke("unpacking");
            }, cancellationToken);
            if (!isPublished)
            {
                return PrepareResult.Gone;
            }

            _file.Write(state with { Step = SwapStep.Prepared });
            isBegun = false;
            Done?.Invoke("prepared");
            return PrepareResult.Prepared;
        }
        catch (InvalidDataException)
        {
            return PrepareResult.NotReadable;
        }
        catch (FileNotFoundException)
        {
            return PrepareResult.Gone;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PrepareResult.NotSaved;
        }
        finally
        {
            if (isBegun)
            {
                Try(() => TryCleanUp());
            }
        }
    }

    // False when there is something to finish first, which only a start can do. The state goes last: it names the rest.
    private bool TryCleanUp()
    {
        if (!_file.Exists)
        {
            return true;
        }

        if (_file.Read() is not { } state)
        {
            // It names nothing that can be trusted.
            _file.Delete();
            return true;
        }

        if (!state.IsKnown || state.Step == SwapStep.PuttingBack || (state.Step == SwapStep.Replacing && state.To == version))
        {
            return false;
        }

        new ProgramFiles(_program, state, Done).CleanUp(version);
        _file.Delete();
        Done?.Invoke("cleaned up");
        return true;
    }

    // The next start has nothing to tell of it, and deletes what was unpacked.
    private void Forget() => Try(() =>
    {
        if (_file.Read() is { Step: SwapStep.Prepared } state)
        {
            _file.Write(state with { Step = SwapStep.Ended, Outcome = SwapOutcome.Cancelled });
        }
    });

    private static void Try(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The state is still there, and a later start does it.
        }
    }
}
