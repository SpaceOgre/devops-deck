namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>The page is this caller's to write in, until <paramref name="Page"/> is disposed.</summary>
public sealed record WikiHeld(IDisposable Page);

/// <summary>Another window of the app writes in the page.</summary>
public sealed record WikiHeldElsewhere;

/// <summary>The page cannot be had now, and no other window has it.</summary>
/// <param name="Why">Why, in words that may be shown.</param>
public sealed record WikiNotHeld(string Why);

/// <summary>What became of asking for a page to write in.</summary>
public union WikiHold(WikiHeld, WikiHeldElsewhere, WikiNotHeld)
{
    /// <summary>The hold, or null: there is none.</summary>
    public IDisposable? Page => this is WikiHeld held ? held.Page : null;

    /// <summary>Why there is no hold; null while there is one.</summary>
    public string? Problem => this switch
    {
        WikiHeld => null,
        WikiHeldElsewhere => "This page is being written in another window of the app. Close it there first.",
        WikiNotHeld refused => refused.Why,
    };
}

/// <summary>The lock file of each page that is written in: how two windows of the app know of each other.</summary>
internal sealed class WikiPageLocks
{
    // Of this window, by their file. Asked before the file is: a refusal by our own is no other window's.
    private readonly HashSet<string> _here = [];
    private readonly Lock _gate = new();

    public WikiHold Take(string path)
    {
        lock (_gate)
        {
            if (_here.Contains(path))
            {
                return new WikiNotHeld("This page is still being closed here. Try again in a moment.");
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                _here.Add(path);
                return new WikiHeld(new Lease(this, path, file));
            }
            catch (IOException ex) when (IsShared(ex))
            {
                return new WikiHeldElsewhere();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Also what Windows answers while the last lock's file is not quite deleted, as a scanner still has it open.
                return new WikiNotHeld("This computer does not let the app write where it keeps your text. Try again in a moment.");
            }
        }
    }

    // A sharing violation; on Unix EWOULDBLOCK, whose number is macOS's or Linux's.
    private static bool IsShared(IOException ex) => OperatingSystem.IsWindows() ? (ex.HResult & 0xFFFF) == 32 : ex.HResult is 35 or 11;

    private sealed class Lease(WikiPageLocks owner, string path, FileStream file) : IDisposable
    {
        private bool _isDone;

        public void Dispose()
        {
            lock (owner._gate)
            {
                if (_isDone)
                {
                    return; // another may have it by now
                }

                _isDone = true;
                file.Dispose();
                owner._here.Remove(path);
            }
        }
    }
}
