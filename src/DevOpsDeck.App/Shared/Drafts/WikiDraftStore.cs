using System.Text.Json;
using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>
/// The wiki pages written and not saved, a folder per connection beside the draft comments. As those, they exist nowhere else:
/// Clear stored lists leaves them, and only Disconnect deletes them, saying how many first.
/// </summary>
/// <param name="folder">The drafts folder; null keeps them in memory (tests).</param>
/// <param name="time">The clock, for the name of a file set aside.</param>
/// <param name="log">Gets no text, title or file name of a page.</param>
public sealed class WikiDraftStore(string? folder, TimeProvider time, IAppLog log)
{
    private readonly Dictionary<string, ConnectionWikiDrafts> _connections = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The texts of the connection <paramref name="cacheKey"/> (<c>ActiveConnection.CacheKey</c>); always the same object.</summary>
    public ConnectionWikiDrafts For(string cacheKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(cacheKey);
        if (!_connections.TryGetValue(cacheKey, out var drafts))
        {
            drafts = new ConnectionWikiDrafts(folder is null ? null : Path.Combine(folder, "wiki-" + DraftFiles.NameOf(cacheKey.ToLowerInvariant())), time, log);
            _connections[cacheKey] = drafts;
        }

        return drafts;
    }
}

/// <summary>
/// One connection's wiki texts, a file for each page. <see cref="KeepAsync"/> takes a text as it is typed and writes it on another
/// thread, at once and the newest only; that thread keeps the process alive, so closing the app never cuts it off. What cannot be
/// written stays in memory until the app closes, and the caller is told.
/// </summary>
public sealed class ConnectionWikiDrafts
{
    private readonly string? _folder;
    private readonly TimeProvider _time;
    private readonly IAppLog _log;

    // _disk first, then _gate, never the other way: the writer holds the disk while it takes what is newest.
    private readonly Lock _disk = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<WikiDraftKey, WikiDraft> _drafts = [];
    private readonly Dictionary<WikiDraftKey, (WikiDraft Draft, TaskCompletionSource<bool> Written)> _waiting = [];
    private readonly Dictionary<(WikiDraftKey Page, string Name), byte[]> _pictures = [];

    // Files that are not this version's to change, by name, and why.
    private readonly Dictionary<string, string> _blocked = new(StringComparer.OrdinalIgnoreCase);

    // Texts whose newest is in memory alone: the last write of them failed.
    private readonly HashSet<WikiDraftKey> _unwritten = [];
    private string? _setAside;
    private bool _read;
    private bool _isWriting;

    internal ConnectionWikiDrafts(string? folder, TimeProvider time, IAppLog log)
    {
        _folder = folder;
        _time = time;
        _log = log;
    }

    /// <summary>Raised after a page got a text or lost it, on the thread that did it; not while one is typed.</summary>
    public event EventHandler? Changed;

    /// <summary>Every text, whatever its project.</summary>
    public IReadOnlyList<WikiDraft> All
    {
        get
        {
            Read();
            lock (_gate)
            {
                return [.. _drafts.Values];
            }
        }
    }

    /// <summary>What is wrong with a file, for the user: set aside, or not to be used now. Null when nothing is.</summary>
    public string? Problem
    {
        get
        {
            Read();
            lock (_gate)
            {
                return _blocked.Values.FirstOrDefault() ?? _setAside;
            }
        }
    }

    public WikiDraft? Find(WikiDraftKey page)
    {
        Read();
        lock (_gate)
        {
            return _drafts.GetValueOrDefault(page);
        }
    }

    /// <summary>What is wrong with a text kept for <paramref name="page"/>, and where its file is; null when nothing is.</summary>
    public string? ProblemOf(WikiDraftKey page)
    {
        ArgumentNullException.ThrowIfNull(page);
        Read();
        if (_folder is null)
        {
            return null;
        }

        if (IsBlocked(page, out var why))
        {
            return $"{why} It is {PathOf(page)}.";
        }

        try
        {
            return Directory.Exists(_folder) && Directory.EnumerateFiles(_folder, page.FileName + ".unreadable-*").Order(StringComparer.Ordinal).LastOrDefault() is { } aside
                ? $"A text you wrote for this page before could not be read. Its file is kept as {aside}."
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether the page's newest text, or a picture of it, is in memory alone.</summary>
    public bool IsUnwritten(WikiDraftKey page)
    {
        lock (_disk)
        {
            lock (_gate)
            {
                return _unwritten.Contains(page) || (_folder is not null && _pictures.Keys.Any(p => p.Page == page));
            }
        }
    }

    /// <summary>Whether that picture is in memory alone.</summary>
    public bool IsUnwritten(WikiDraftKey page, string name)
    {
        lock (_disk)
        {
            return _folder is not null && _pictures.ContainsKey((page, name));
        }
    }

    /// <summary>
    /// The page is written in from now on, until the result is disposed; null while another window of the app does. Its text is read
    /// from disk again first: that window may have left a newer one. One that could not be written is kept while it is the later, and
    /// written again.
    /// </summary>
    public IDisposable? Open(WikiDraftKey page)
    {
        ArgumentNullException.ThrowIfNull(page);
        Read();
        if (_folder is null)
        {
            return new MemoryStream();
        }

        FileStream held;
        try
        {
            Directory.CreateDirectory(_folder);
            held = new FileStream(PathOf(page, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        lock (_disk)
        {
            bool isWaiting;
            WikiDraft? mine;
            lock (_gate)
            {
                isWaiting = _waiting.ContainsKey(page);
                mine = _unwritten.Contains(page) ? _drafts.GetValueOrDefault(page) : null;
            }

            if (!isWaiting && File.Exists(PathOf(page)))
            {
                ReadFile(PathOf(page));
            }

            if (!isWaiting && mine is not null)
            {
                WriteAgain(mine);
            }
        }

        return held;
    }

    private void WriteAgain(WikiDraft mine)
    {
        lock (_gate)
        {
            if (_drafts.GetValueOrDefault(mine.Page) is { } there && there.At > mine.At)
            {
                _unwritten.Remove(mine.Page);
                return;
            }

            _drafts[mine.Page] = mine;
        }

        try
        {
            Write(mine);
        }
        catch (DraftsNotSavedException)
        {
            // Logged, and still marked: the editor says so.
        }
    }

    /// <summary>Takes <paramref name="draft"/> as the page's text; completes once it is on disk (true) or cannot be written.</summary>
    public Task<bool> KeepAsync(WikiDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Read();
        bool isNew;
        TaskCompletionSource<bool> written;
        lock (_gate)
        {
            isNew = !_drafts.ContainsKey(draft.Page);
            _drafts[draft.Page] = draft;
            written = _waiting.TryGetValue(draft.Page, out var waiting) ? waiting.Written : new(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting[draft.Page] = (draft, written);
            if (!_isWriting)
            {
                _isWriting = true;
                new Thread(WriteWaiting) { Name = "Wiki drafts", IsBackground = false }.Start();
            }
        }

        if (isNew)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return written.Task;
    }

    /// <summary>The same, on disk before it returns.</summary>
    /// <exception cref="DraftsNotSavedException">It is not on disk.</exception>
    public void Save(WikiDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Read();
        bool isNew;
        lock (_disk)
        {
            lock (_gate)
            {
                isNew = !_drafts.ContainsKey(draft.Page);
                _drafts[draft.Page] = draft;
                if (_waiting.Remove(draft.Page, out var waiting))
                {
                    waiting.Written.SetResult(true);
                }
            }

            Write(draft);
        }

        if (isNew)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The page has no text of its own any more: saved, or discarded by the user. False when its file is still there.</summary>
    public bool Remove(WikiDraftKey page)
    {
        ArgumentNullException.ThrowIfNull(page);
        Read();
        bool was;
        bool isGone;
        lock (_disk)
        {
            lock (_gate)
            {
                was = _drafts.Remove(page);
                _unwritten.Remove(page);
                if (_waiting.Remove(page, out var waiting))
                {
                    waiting.Written.SetResult(true);
                }

                foreach (var picture in _pictures.Keys.Where(p => p.Page == page).ToList())
                {
                    _pictures.Remove(picture);
                }
            }

            isGone = Delete(() =>
            {
                if (_folder is not null && !IsBlocked(page, out _))
                {
                    File.Delete(PathOf(page));
                    DeleteFolder(PathOf(page, string.Empty));
                }
            });
        }

        if (was)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return isGone;
    }

    /// <summary>Keeps a picture of the page's text beside it.</summary>
    /// <exception cref="DraftsNotSavedException">It is not on disk; it is held until the app closes.</exception>
    public void SavePicture(WikiDraftKey page, string name, ReadOnlyMemory<byte> content)
    {
        ArgumentNullException.ThrowIfNull(page);
        lock (_disk)
        {
            if (_folder is null)
            {
                _pictures[(page, name)] = content.ToArray();
                return;
            }

            try
            {
                DraftFiles.Write(PicturePath(page, name), stream => stream.Write(content.Span));
                _pictures.Remove((page, name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _pictures[(page, name)] = content.ToArray();
                _log.Warning("drafts", $"A picture of a wiki text could not be written: {ex.GetType().Name}.");
                throw new DraftsNotSavedException("The picture could not be kept on this computer.", ex);
            }
        }
    }

    /// <summary>A picture kept beside the page's text, or null when it is not there.</summary>
    public byte[]? ReadPicture(WikiDraftKey page, string name)
    {
        lock (_disk)
        {
            if (_pictures.TryGetValue((page, name), out var held))
            {
                return held;
            }

            try
            {
                return _folder is not null && PicturePath(page, name) is var path && File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>Whether a file set aside is still there: Disconnect deletes it with the texts.</summary>
    public bool HasSetAside => _folder is not null && Directory.Exists(_folder) && Directory.EnumerateFiles(_folder, "*.unreadable-*").Any();

    /// <summary>Deletes every text, picture and file set aside; false when something is still there.</summary>
    public bool DeleteAll()
    {
        bool deleted;
        lock (_disk)
        {
            lock (_gate)
            {
                foreach (var (_, written) in _waiting.Values)
                {
                    written.SetResult(true);
                }

                _drafts.Clear();
                _waiting.Clear();
                _pictures.Clear();
                _unwritten.Clear();
                _blocked.Clear();
                _setAside = null;
            }

            deleted = Delete(() => DeleteFolder(_folder));

            // What could not be deleted is read again, so the app never says fewer than there are.
            _read = deleted;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return deleted;
    }

    private void WriteWaiting()
    {
        while (true)
        {
            lock (_disk)
            {
                TaskCompletionSource<bool> written;
                WikiDraft draft;
                lock (_gate)
                {
                    if (_waiting.Count == 0)
                    {
                        _isWriting = false;
                        return;
                    }

                    (var page, (draft, written)) = _waiting.First();
                    _waiting.Remove(page);
                }

                try
                {
                    Write(draft);
                    written.SetResult(true);
                }
#pragma warning disable CA1031 // On a thread of its own any exception would end the app; the text is still in memory.
                catch (Exception)
#pragma warning restore CA1031
                {
                    written.SetResult(false);
                }
            }
        }
    }

    private void Write(WikiDraft draft)
    {
        if (_folder is null)
        {
            return;
        }

        lock (_gate)
        {
            // Until it is on disk.
            _unwritten.Add(draft.Page);
        }

        if (IsBlocked(draft.Page, out var why))
        {
            throw new DraftsNotSavedException(why);
        }

        try
        {
            DraftFiles.Write(PathOf(draft.Page), stream => JsonSerializer.Serialize(stream, new WikiDraftFile(WikiDraftFile.CurrentVersion, draft), WikiDraftJsonContext.Default.WikiDraftFile));
            lock (_gate)
            {
                _unwritten.Remove(draft.Page);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("drafts", $"A wiki text could not be written: {ex.GetType().Name}.");
            throw new DraftsNotSavedException("Your text could not be kept on this computer: its file cannot be written now.", ex);
        }
    }

    private void Read()
    {
        lock (_disk)
        {
            if (_read)
            {
                return;
            }

            _read = true;
            try
            {
                if (_folder is null || !Directory.Exists(_folder))
                {
                    return;
                }

                foreach (var file in Directory.GetFiles(_folder, "*.json").Where(f => !Path.GetFileName(f).Contains(".unreadable-", StringComparison.Ordinal)))
                {
                    ReadFile(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warning("drafts", $"The wiki texts could not be read: {ex.GetType().Name}.");
                _read = false;
            }
        }
    }

    private void ReadFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        lock (_gate)
        {
            _blocked.Remove(name);
        }

        try
        {
            var content = File.ReadAllBytes(path);
            switch (Parse(content))
            {
                case { Version: > WikiDraftFile.CurrentVersion }:
                    Block(name, "A wiki text was kept by a newer version of the app. This version cannot show it and leaves it as it is.");
                    break;
                case { Draft: { Page.Path: not null, Base: not null, Text: not null, Pictures: not null } draft } when draft.Page.FileName == name:
                    lock (_gate)
                    {
                        _drafts[draft.Page] = draft;
                    }

                    break;
                default:
                    _setAside = $"A wiki text could not be read. Its file is kept as {DraftFiles.PutAside(path, _time.GetUtcNow())}.";
                    _log.Warning("drafts", "A wiki text could not be read and was set aside.");
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Held by another program: never written over.
            _log.Warning("drafts", $"A wiki text could not be opened: {ex.GetType().Name}.");
            Block(name, "The file with a wiki text of yours cannot be opened now. Another program may be using it.");
        }

        void Block(string file, string why)
        {
            lock (_gate)
            {
                _blocked[file] = why;
            }
        }
    }

    private static WikiDraftFile? Parse(byte[] content)
    {
        try
        {
            return JsonSerializer.Deserialize(content, WikiDraftJsonContext.Default.WikiDraftFile);
        }
        catch (JsonException)
        {
            // A newer version's text may not fit today's shape: its number alone decides.
            return DraftFiles.VersionOf(new MemoryStream(content)) is { } version ? new WikiDraftFile(version, null) : null;
        }
    }

    private bool IsBlocked(WikiDraftKey page, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? why)
    {
        lock (_gate)
        {
            return _blocked.TryGetValue(page.FileName, out why);
        }
    }

    private bool Delete(Action delete)
    {
        try
        {
            delete();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("drafts", $"A wiki text could not be deleted: {ex.GetType().Name}.");
            return false;
        }
    }

    private static void DeleteFolder(string? folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private string PathOf(WikiDraftKey page, string ending = ".json") => Path.Combine(_folder!, page.FileName + ending);

    // The names the app gives pictures hold letters, digits, - and _ alone (PrepareImage.NameFor); one read from disk is not trusted.
    private string PicturePath(WikiDraftKey page, string name) => Path.Combine(PathOf(page, string.Empty), Path.GetFileName(name));
}
