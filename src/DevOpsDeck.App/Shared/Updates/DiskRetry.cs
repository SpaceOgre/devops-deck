namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// Tries a change of a file again for some seconds: a virus scanner opens each new file for a moment, and a second start of
/// the app holds its exe until it has handed over.
/// </summary>
internal static class DiskRetry
{
    /// <summary>How long.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static int _givesUp;

    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// The next change that is refused is not tried again, and those after it are: for the tests' own app, which knows that what
    /// is in the way stays there. A short limit instead would also end what waits for a scanner.
    /// </summary>
    internal static void GiveUpOnce() => _givesUp = 1;

    /// <summary>Runs <paramref name="change"/>; its last failure is thrown.</summary>
    public static void Run(Action change, TimeSpan? limit = null)
    {
        var started = Environment.TickCount64;
        while (true)
        {
            try
            {
                change();
                return;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException and not (FileNotFoundException or DirectoryNotFoundException)
                && !IsFull(ex) && Interlocked.Exchange(ref _givesUp, 0) == 0 && Environment.TickCount64 - started < (limit ?? Limit).TotalMilliseconds)
            {
                Thread.Sleep(_pause);
            }
        }
    }

    /// <summary>
    /// Copies a file's bytes, not its attributes or its rights, which are those of the folder it comes into. Whole and on the
    /// disk before anything rests on it.
    /// </summary>
    public static void Copy(string from, string to) => Copy(() => new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read), to);

    /// <summary>The same for what <paramref name="from"/> opens, at each try.</summary>
    public static void Copy(Func<Stream> from, string to) => Run(() =>
    {
        using var source = from();
        using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        source.CopyTo(target);
        target.Flush(flushToDisk: true);
    });

    // ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL: waiting does not help.
    private static bool IsFull(Exception ex) => (ex.HResult & 0xFFFF) is 39 or 112;
}
