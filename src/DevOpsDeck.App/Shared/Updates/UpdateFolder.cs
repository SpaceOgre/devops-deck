namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The folder of the updates (<c>AppPaths.UpdatesDirectory</c>): the signed update file of the version on offer and at most
/// one download. It is not the person's data and not the program: everything in it can be fetched again. Only files with the
/// names it gives are ever deleted.
/// </summary>
internal sealed class UpdateFolder(string path)
{
    private const string Unfinished = ".part";

    public string Path => path;

    /// <summary>The update file kept from the last look, or null. The reader checks its signature again: a disk is no proof.</summary>
    public async Task<byte[]?> ReadOfferAsync()
    {
        var file = File(UpdateAddresses.FileName);
        return System.IO.File.Exists(file) && new FileInfo(file).Length <= UpdateReader.MaxBytes ? await System.IO.File.ReadAllBytesAsync(file) : null;
    }

    public async Task KeepOfferAsync(byte[] offer)
    {
        Directory.CreateDirectory(path);
        var file = File(UpdateAddresses.FileName);
        try
        {
            await System.IO.File.WriteAllBytesAsync(file + Unfinished, offer);
            System.IO.File.Move(file + Unfinished, file, overwrite: true);
        }
        finally
        {
            System.IO.File.Delete(file + Unfinished);
        }
    }

    /// <summary>Whether the download is there and is the published one; one that is not is deleted.</summary>
    public async Task<bool> HasAsync(UpdateManifestFile download, CancellationToken cancellationToken)
    {
        var file = File(download.Name);
        if (!System.IO.File.Exists(file))
        {
            return false;
        }

        UpdatePackageResult result;
        await using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = await UpdatePackage.CheckAsync(stream, download, cancellationToken);
        }

        if (result == UpdatePackageResult.AsPublished)
        {
            return true;
        }

        System.IO.File.Delete(file);
        return false;
    }

    /// <summary>
    /// Writes a download with <paramref name="write"/> and gives it its name only when it is the published one; whatever
    /// else happens, nothing of it is left. Another version's download goes first.
    /// </summary>
    public async Task<UpdatePackageResult> SaveAsync(UpdateManifestFile download, Func<Stream, Task> write, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(path);
        DeleteDownloads();
        var file = File(download.Name);
        var unfinished = file + Unfinished;
        try
        {
            UpdatePackageResult result;
            await using (var stream = new FileStream(unfinished, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                await write(stream);
                await stream.FlushAsync(cancellationToken);
                stream.Position = 0;
                result = await UpdatePackage.CheckAsync(stream, download, cancellationToken);
            }

            if (result == UpdatePackageResult.AsPublished)
            {
                System.IO.File.Move(unfinished, file, overwrite: true);
            }

            return result;
        }
        finally
        {
            System.IO.File.Delete(unfinished);
        }
    }

    /// <summary>Deletes the offer and the downloads.</summary>
    public void Clear()
    {
        DeleteDownloads();
        DeleteUnfinished();
        if (Directory.Exists(path))
        {
            System.IO.File.Delete(File(UpdateAddresses.FileName));
        }
    }

    /// <summary>Deletes what a run that ended in the middle left behind.</summary>
    public void DeleteUnfinished()
    {
        Delete($"{UpdateReader.App}-*", ".zip" + Unfinished);
        Delete(UpdateAddresses.FileName + "*", UpdateAddresses.FileName + Unfinished);
    }

    private void DeleteDownloads() => Delete($"{UpdateReader.App}-*", ".zip");

    private void Delete(string pattern, string ending)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, pattern).Where(f => f.EndsWith(ending, StringComparison.Ordinal)).ToList())
        {
            System.IO.File.Delete(file);
        }
    }

    private string File(string name) => System.IO.Path.Combine(path, name);
}
