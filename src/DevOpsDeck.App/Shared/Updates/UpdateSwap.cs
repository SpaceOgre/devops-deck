namespace DevOpsDeck.App.Shared.Updates;

/// <summary>What became of making an update ready to install.</summary>
internal enum PrepareResult
{
    Prepared,

    /// <summary>The app may not write in its own folder, or its exe has another name than the download's.</summary>
    NotHere,

    /// <summary>The download is not the published one, or is no longer there.</summary>
    Gone,

    /// <summary>The zip is not in the form this version knows.</summary>
    NotReadable,

    /// <summary>It could not be unpacked: no room, most likely.</summary>
    NotSaved,
}

/// <summary>
/// The running app's part of the exchange: it unpacks the checked download beside itself, and tells afterwards how it went.
/// The files are exchanged by the new version, once this one has closed (<c>Shell/UpdateInstaller</c>).
/// </summary>
/// <param name="updates">The updates' folder.</param>
/// <param name="exe">The running exe.</param>
internal sealed class UpdateSwap(string updates, string exe)
{
    private const string NextPrefix = "next-";
    private const string BeforePrefix = "before-";

    private readonly SwapFile _file = new(updates);

    /// <summary>Checks <paramref name="offer"/>'s download again and unpacks it. Nothing in the program's folder is changed.</summary>
    public async Task<PrepareResult> PrepareAsync(Update offer, UpdateVersion current, CancellationToken cancellationToken)
    {
        var program = Path.GetDirectoryName(exe)!;
        if (!string.Equals(Path.GetFileName(exe), SwapState.Exe, StringComparison.OrdinalIgnoreCase) || !ProgramFiles.CanWrite(program))
        {
            return PrepareResult.NotHere;
        }

        var id = Guid.NewGuid().ToString("N");
        var next = Path.Combine(updates, NextPrefix + id);
        try
        {
            CleanUp();
            if (await UpdateUnpacker.UnpackAsync(Path.Combine(updates, offer.File.Name), offer.File, next, cancellationToken) is not { } files)
            {
                return PrepareResult.Gone;
            }

            _file.Write(new SwapState(SwapStep.Prepared, program, current.ToString(), offer.Version.ToString(), NextPrefix + id, BeforePrefix + id, files));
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
    }

    /// <summary>The exchange that ended with the version in use, once; null when there was none.</summary>
    public SwapState? TakeEnded()
    {
        if (_file.Read() is not { IsUnderWay: false } state)
        {
            return null;
        }

        _file.Delete();
        return state.Step == SwapStep.Ended ? state : null;
    }

    /// <summary>Deletes unpacked versions that no exchange needs; one still in use goes the next time.</summary>
    public void CleanUp()
    {
        if (!Directory.Exists(updates) || _file.Read() is { IsUnderWay: true })
        {
            return;
        }

        foreach (var folder in Directory.EnumerateDirectories(updates, NextPrefix + "*").Concat(Directory.EnumerateDirectories(updates, BeforePrefix + "*")).ToList())
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The installer may still be closing.
            }
        }
    }
}
