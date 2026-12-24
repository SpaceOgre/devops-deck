namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The changes in the program's folder, in the order that leaves a version that starts wherever they stop. Each file comes
/// in under another name first and takes its place by a rename, which is whole or not at all. The exe goes last when a
/// version comes in and first when it is put back, so whenever the others are mixed the exe is the old one, and it puts
/// them right before it loads any of them (<see cref="Repair"/>).
/// </summary>
/// <param name="state">What is exchanged.</param>
/// <param name="updates">The updates' folder.</param>
/// <param name="done">Told after each change; the tests cut the process there.</param>
internal sealed class ProgramFiles(SwapState state, string updates, Action<string>? done = null)
{
    private const string Coming = ".devopsdeck-new";

    private readonly string _next = Path.Combine(updates, state.Next);
    private readonly string _before = Path.Combine(updates, state.Before);

    private IEnumerable<string> Others => state.Files.Where(f => f != SwapState.Exe);

    /// <summary>
    /// Whether no process runs from the folder: Windows opens none of a running program's files for writing. A folder or file
    /// that refuses this person throws <see cref="UnauthorizedAccessException"/>.
    /// </summary>
    public bool IsFree(TimeSpan limit)
    {
        try
        {
            foreach (var file in state.Files.Select(InProgram).Where(File.Exists))
            {
                DiskRetry.Run(() => new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(), limit);
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Copies the files that will be replaced to the updates' folder; gives those the old version has not.</summary>
    public IReadOnlyList<string> Keep()
    {
        if (Directory.Exists(_before))
        {
            Directory.Delete(_before, recursive: true);
        }

        Directory.CreateDirectory(_before);
        var added = new List<string>();
        foreach (var name in state.Files)
        {
            if (File.Exists(InProgram(name)))
            {
                Copy(InProgram(name), Path.Combine(_before, name));
            }
            else
            {
                added.Add(name);
            }

            done?.Invoke($"kept {name}");
        }

        return added;
    }

    /// <summary>Copies the new files into the folder under other names: all that needs room on the disk is done then.</summary>
    public void Bring()
    {
        foreach (var name in state.Files)
        {
            Copy(Path.Combine(_next, name), InProgram(name) + Coming);
            done?.Invoke($"brought {name}");
        }
    }

    /// <summary>The new files take their places, the exe last.</summary>
    public void Place()
    {
        foreach (var name in Others.Append(SwapState.Exe))
        {
            Rename(name);
            done?.Invoke($"placed {name}");
        }
    }

    /// <summary>Whether the old version's files are all still there to put back.</summary>
    public bool HasBefore => state.Files.All(f => state.Added?.Contains(f) == true || File.Exists(Path.Combine(_before, f)));

    /// <summary>Puts the old exe back; <see cref="Repair"/> does the rest.</summary>
    public void PutBackExe()
    {
        Copy(Path.Combine(_before, SwapState.Exe), InProgram(SwapState.Exe) + Coming);
        done?.Invoke("brought back the exe");
        Rename(SwapState.Exe);
        done?.Invoke("put back the exe");
    }

    /// <summary>With the old exe in its place: makes all other files the old version's, however many of them are.</summary>
    public void Repair()
    {
        foreach (var name in Others)
        {
            if (state.Added?.Contains(name) == true)
            {
                DiskRetry.Run(() => File.Delete(InProgram(name)));
            }
            else
            {
                Copy(Path.Combine(_before, name), InProgram(name) + Coming);
                Rename(name);
            }

            done?.Invoke($"put back {name}");
        }

        DeleteBrought();
    }

    /// <summary>Deletes what came in and did not take its place.</summary>
    public void DeleteBrought()
    {
        foreach (var name in state.Files)
        {
            DiskRetry.Run(() => File.Delete(InProgram(name) + Coming));
        }
    }

    /// <summary>Whether this person may make and delete a file in <paramref name="program"/>.</summary>
    public static bool CanWrite(string program)
    {
        try
        {
            using var _ = new FileStream(
                Path.Combine(program, Guid.NewGuid().ToString("N") + Coming), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string InProgram(string name) => Path.Combine(state.Program, name);

    private void Rename(string name) =>
        DiskRetry.Run(() => File.Move(InProgram(name) + Coming, InProgram(name), overwrite: true));

    // Its bytes, not its attributes or its rights, which are those of the folder it comes into.
    private static void Copy(string from, string to) => DiskRetry.Run(() =>
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        source.CopyTo(target);
        target.Flush(flushToDisk: true);
    });
}
