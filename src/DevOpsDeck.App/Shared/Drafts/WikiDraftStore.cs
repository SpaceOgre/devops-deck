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

    /// <summary>What a close of the app asks about: the texts that are in memory alone.</summary>
    public UnwrittenWikiTexts Unwritten => field ??= new UnwrittenWikiTexts(() => [.. _connections.Values]);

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
    private readonly IAppLog _log;

    // _disk first, then _gate, never the other way: the writer holds the disk while it takes what is newest. What is in memory is
    // _gate's alone, so typing and looking never wait for the disk.
    private readonly Lock _disk = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<WikiDraftKey, WikiDraft> _drafts = [];

    // The newest of each page for the writer; without a text its file goes.
    private readonly Dictionary<WikiDraftKey, (WikiDraft? Draft, TaskCompletionSource<bool> Written)> _waiting = [];
    private readonly Dictionary<(WikiDraftKey Page, string Name), byte[]> _pictures = [];

    // Texts whose newest is in memory alone: the last write of them failed.
    private readonly HashSet<WikiDraftKey> _unwritten = [];

    private readonly WikiPageLocks _locks = new();

    // The pages this window has, once what another left there was read.
    private readonly HashSet<WikiDraftKey> _heldHere = [];

    private readonly WikiDraftFiles _files;
    private volatile bool _read;
    private bool _isWriting;

    internal ConnectionWikiDrafts(string? folder, TimeProvider time, IAppLog log)
    {
        _folder = folder;
        _log = log;
        _files = new WikiDraftFiles(time, log, name =>
        {
            lock (_gate)
            {
                return _drafts.Keys.Any(k => k.FileName == name);
            }
        });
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

    /// <summary>What is wrong with each file that is, for the user, a line each: set aside, or not to be used now. Null when nothing is.</summary>
    public string? Problem
    {
        get
        {
            Read();
            return _files.Problem;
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

        if (_files.WhyBlocked(page) is { } why)
        {
            return why;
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
        lock (_gate)
        {
            return _unwritten.Contains(page) || (_folder is not null && _pictures.Keys.Any(p => p.Page == page));
        }
    }

    /// <summary>Whether that picture is in memory alone.</summary>
    public bool IsUnwritten(WikiDraftKey page, string name)
    {
        lock (_gate)
        {
            return _folder is not null && _pictures.ContainsKey((page, name));
        }
    }

    /// <summary>
    /// The page is written in from now on, until the result is disposed, unless another window of the app does. Its text is read
    /// from disk again first: that window may have left a newer one. One that could not be written is kept while it is the later, and
    /// written again. When it was written without having seen the one on disk, that one is set aside. What passes by itself is waited for,
    /// a second at most: this window letting go of the page, or a lock file that Windows has not quite deleted.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="isOver">Whether nobody waits for it any more, which ends the wait; the caller disposes what it gets all the same.</param>
    public async Task<WikiHold> OpenAsync(WikiDraftKey page, Func<bool>? isOver = null)
    {
        for (var tries = 20; ; tries--)
        {
            var hold = await Task.Run(() => TryOpen(page));
            if (hold is not WikiNotHeld || tries == 0 || isOver?.Invoke() == true)
            {
                return hold;
            }

            await Task.Delay(50);
        }
    }

    /// <summary>The same, at once: it waits for the disk alone. Null: it cannot be had now.</summary>
    public IDisposable? Open(WikiDraftKey page) => TryOpen(page).Page;

    private WikiHold TryOpen(WikiDraftKey page)
    {
        ArgumentNullException.ThrowIfNull(page);
        Read();
        if (_folder is null)
        {
            return new WikiHeld(new MemoryStream());
        }

        var hold = _locks.Take(PathOf(page, ".lock"));
        if (hold.Page is not { } held)
        {
            return hold;
        }

        lock (_disk)
        {
            bool isWaiting;
            WikiDraft? mine;
            lock (_gate)
            {
                isWaiting = _waiting.ContainsKey(page);
                mine = _unwritten.Contains(page) ? _drafts.GetValueOrDefault(page) : null;
                _heldHere.Add(page);
            }

            if (!isWaiting && File.Exists(PathOf(page)))
            {
                if (mine is not null && _files.IsUnseen(page))
                {
                    _files.LookAgain(page, PathOf(page));
                }
                else
                {
                    Take(PathOf(page));
                }
            }

            if (!isWaiting && mine is not null)
            {
                WriteAgain(mine);
            }
        }

        return new WikiHeld(new Held(this, page, held));
    }

    private sealed class Held(ConnectionWikiDrafts drafts, WikiDraftKey page, IDisposable file) : IDisposable
    {
        public void Dispose()
        {
            lock (drafts._gate)
            {
                drafts._heldHere.Remove(page);
            }

            file.Dispose();
        }
    }

    /// <summary>The texts that are in memory alone, or have a picture that is.</summary>
    internal IReadOnlyList<WikiDraft> Unwritten
    {
        get
        {
            lock (_gate)
            {
                return _folder is null ? [] : [.. _unwritten.Union(_pictures.Keys.Select(p => p.Page)).Where(_drafts.ContainsKey).Select(p => _drafts[p])];
            }
        }
    }

    /// <summary>What of the page is in memory alone is written once more; false when it still cannot be. It waits for the disk.</summary>
    public bool TryAgain(WikiDraftKey page)
    {
        ArgumentNullException.ThrowIfNull(page);
        bool isHere;
        lock (_gate)
        {
            isHere = _heldHere.Contains(page);
        }

        // One that no editor has any more: another window may have written a later one, or be writing now.
        using var held = isHere || !IsUnwritten(page) ? null : Open(page);
        if (!isHere && held is null)
        {
            return !IsUnwritten(page);
        }

        lock (_disk)
        {
            List<KeyValuePair<(WikiDraftKey Page, string Name), byte[]>> pictures;
            WikiDraft? mine;
            lock (_gate)
            {
                pictures = [.. _pictures.Where(p => p.Key.Page == page)];
                mine = _unwritten.Contains(page) ? _drafts.GetValueOrDefault(page) : null;
            }

            try
            {
                foreach (var ((_, name), content) in pictures)
                {
                    SavePicture(page, name, content);
                }

                if (mine is not null)
                {
                    Write(mine);
                }
            }
            catch (DraftsNotSavedException)
            {
                // Logged, and still marked.
            }
        }

        return !IsUnwritten(page);
    }

    /// <summary>The same for every page, those that wait for the writer too.</summary>
    internal void TryAllAgain()
    {
        if (_folder is null)
        {
            return;
        }

        lock (_gate)
        {
            _unwritten.UnionWith(_waiting.Where(w => w.Value.Draft is not null).Select(w => w.Key));
        }

        foreach (var draft in Unwritten)
        {
            TryAgain(draft.Page);
        }
    }

    /// <summary>What was set aside for the page in this run, since what was written here was not made from it; null: nothing.</summary>
    public string? AsideOf(WikiDraftKey page) => _files.AsideOf(page);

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
        Task<bool> written;
        lock (_gate)
        {
            isNew = !_drafts.ContainsKey(draft.Page);
            _drafts[draft.Page] = draft;
            written = Queue(draft.Page, draft);
        }

        if (isNew)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return written;
    }

    /// <summary>
    /// The page's text is its own again while it is typed: there is none here from now on. Completes once its file and pictures are gone
    /// (true) or cannot be deleted.
    /// </summary>
    public Task<bool> ForgetAsync(WikiDraftKey page)
    {
        ArgumentNullException.ThrowIfNull(page);
        Read();
        bool was;
        Task<bool> gone;
        lock (_gate)
        {
            was = TakeOut(page);
            gone = Queue(page, null);
        }

        if (was)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return gone;
    }

    // Under _gate.
    private Task<bool> Queue(WikiDraftKey page, WikiDraft? draft)
    {
        var written = _waiting.TryGetValue(page, out var waiting) ? waiting.Written : new(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[page] = (draft, written);
        if (!_isWriting)
        {
            _isWriting = true;
            new Thread(WriteWaiting) { Name = "Wiki drafts", IsBackground = false }.Start();
        }

        return written.Task;
    }

    // Under _gate.
    private bool TakeOut(WikiDraftKey page)
    {
        _unwritten.Remove(page);
        foreach (var picture in _pictures.Keys.Where(p => p.Page == page).ToList())
        {
            _pictures.Remove(picture);
        }

        return _drafts.Remove(page);
    }

    // Under _disk.
    private bool DeleteFiles(WikiDraftKey page)
    {
        if (_folder is null)
        {
            return true;
        }

        if (_files.WhyBlocked(page) is not null)
        {
            if (_files.IsUnseen(page))
            {
                return true; // the file has another text, which was never shown
            }

            _files.LookAgain(page, PathOf(page));
            if (_files.WhyBlocked(page) is not null)
            {
                return false;
            }
        }

        // The text last: while anything is left it is still said to be there.
        return Delete(() =>
        {
            DeleteFolder(PathOf(page, string.Empty));
            if (Directory.Exists(_folder))
            {
                File.Delete(PathOf(page));
            }
        });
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

    /// <summary>
    /// The page has no text of its own any more: saved, or discarded by the user. False when its file is still there: then so is the text, here
    /// too.
    /// </summary>
    public bool Remove(WikiDraftKey page)
    {
        ArgumentNullException.ThrowIfNull(page);
        Read();
        bool was;
        lock (_disk)
        {
            lock (_gate)
            {
                if (_waiting.Remove(page, out var waiting))
                {
                    waiting.Written.SetResult(true);
                }
            }

            if (!DeleteFiles(page))
            {
                return false;
            }

            lock (_gate)
            {
                was = TakeOut(page);
            }
        }

        if (was)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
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
                Hold();
                return;
            }

            try
            {
                DraftFiles.Write(PicturePath(page, name), stream => stream.Write(content.Span));
                lock (_gate)
                {
                    _pictures.Remove((page, name));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Hold();
                _log.Warning("drafts", $"A picture of a wiki text could not be written: {ex.GetType().Name}.");
                throw new DraftsNotSavedException("The picture could not be kept on this computer.", ex);
            }
        }

        void Hold()
        {
            var held = content.ToArray();
            lock (_gate)
            {
                _pictures[(page, name)] = held;
            }
        }
    }

    /// <summary>A picture kept beside the page's text, or null when it is not there.</summary>
    public byte[]? ReadPicture(WikiDraftKey page, string name)
    {
        lock (_disk)
        {
            lock (_gate)
            {
                if (_pictures.TryGetValue((page, name), out var held))
                {
                    return held;
                }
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

    /// <summary>Whether that picture is there, also when it cannot be read now.</summary>
    public bool HasPicture(WikiDraftKey page, string name) => IsUnwritten(page, name) || (_folder is not null && File.Exists(PicturePath(page, name)));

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
            }

            _files.Forget();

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
                WikiDraft? draft;
                WikiDraftKey page;
                lock (_gate)
                {
                    if (_waiting.Count == 0)
                    {
                        _isWriting = false;
                        return;
                    }

                    (page, (draft, written)) = _waiting.First();
                    _waiting.Remove(page);
                }

                try
                {
                    var isDone = true;
                    if (draft is null)
                    {
                        isDone = DeleteFiles(page);
                    }
                    else
                    {
                        Write(draft);
                    }

                    written.SetResult(isDone);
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

        // It may be free by now.
        if (_files.WhyBlocked(draft.Page) is not null)
        {
            _files.LookAgain(draft.Page, PathOf(draft.Page));
        }

        if (_files.WhyBlocked(draft.Page) is { } why)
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
        // Once everything was read nobody waits here, whatever is being written.
        if (_read)
        {
            return;
        }

        lock (_disk)
        {
            if (_read)
            {
                return;
            }

            try
            {
                if (Directory.Exists(_folder))
                {
                    foreach (var file in Directory.GetFiles(_folder, "*.json").Where(f => !Path.GetFileName(f).Contains(".unreadable-", StringComparison.Ordinal)))
                    {
                        Take(file);
                    }
                }

                _read = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warning("drafts", $"The wiki texts could not be read: {ex.GetType().Name}.");
            }
        }
    }

    // Under _disk: the file's text is its page's from now on.
    private void Take(string path)
    {
        if (_files.Read(path) is { } draft)
        {
            lock (_gate)
            {
                _drafts[draft.Page] = draft;
            }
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
    private string PicturePath(WikiDraftKey page, string name) => WikiDraftFiles.PictureOf(PathOf(page), name);
}
