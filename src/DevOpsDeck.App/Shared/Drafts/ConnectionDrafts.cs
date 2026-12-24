using System.Globalization;
using System.Text.Json;
using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>
/// One connection's drafts. Every change is on disk before the call returns: a temporary file, flushed to the disk, then
/// renamed over the old one, so a crash leaves either the old drafts or the new. A file that cannot be read is set aside,
/// never written over; one a newer version wrote is left alone, and nothing is saved then.
/// </summary>
public sealed class ConnectionDrafts
{
    private readonly string? _path;
    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly Lock _gate = new();

    // What this run is sending now: read back from disk it is still being sent, not unknown.
    private readonly HashSet<Guid> _sending = [];

    // What an answer changed and the disk did not take (null: gone). The disk still says "being sent", which is read as
    // unknown after a restart; this run knows better, also after reading the file again.
    private readonly Dictionary<Guid, CommentDraft?> _unwritten = [];
    private List<CommentDraft> _drafts = [];
    private (DateTime At, long Length)? _stamp;
    private bool _read;
    private (Guid RepositoryId, int PullRequestId)? _publishing;
    private string? _blocked;

    internal ConnectionDrafts(string? path, TimeProvider time, IAppLog log)
    {
        _path = path;
        _time = time;
        _log = log;
    }

    /// <summary>Raised after the drafts changed, on the thread that changed them.</summary>
    public event EventHandler? Changed;

    /// <summary>Every draft of the connection, whatever its project, in the order they were written.</summary>
    public IReadOnlyList<CommentDraft> All
    {
        get
        {
            lock (_gate)
            {
                ReadIfChanged();
                return [.. _drafts];
            }
        }
    }

    /// <summary>What is wrong with the file, for the user: it was set aside, or cannot be used now. Null when nothing is.</summary>
    public string? Problem
    {
        get
        {
            lock (_gate)
            {
                ReadIfChanged();
                return _blocked ?? SetAside;
            }
        }
    }

    private string? SetAside { get; set; }

    /// <summary>How often <see cref="DeleteAll"/> ran: a draft discarded before is not brought back after it.</summary>
    public int Deletions { get; private set; }

    /// <summary>The drafts of <paramref name="author"/> on one pull request, in the order they were written.</summary>
    public IReadOnlyList<CommentDraft> On(Guid? author, Guid repositoryId, int pullRequestId) =>
        [.. All.Where(d => d.IsFor(author) && d.PullRequestId == pullRequestId && d.RepositoryId == repositoryId)];

    /// <summary>Drafts on that pull request are being published: none may be discarded, whose Undo the result would replace.</summary>
    public bool IsPublishing(Guid repositoryId, int pullRequestId)
    {
        lock (_gate)
        {
            return _publishing == (repositoryId, pullRequestId);
        }
    }

    /// <summary>The publishing of drafts on that pull request begins; it ends when the result is disposed.</summary>
    internal IDisposable Publishing(Guid repositoryId, int pullRequestId)
    {
        SetPublishing((repositoryId, pullRequestId));
        return new PublishingEnd(this);
    }

    private void SetPublishing((Guid RepositoryId, int PullRequestId)? on)
    {
        lock (_gate)
        {
            _publishing = on;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class PublishingEnd(ConnectionDrafts drafts) : IDisposable
    {
        public void Dispose() => drafts.SetPublishing(null);
    }

    public CommentDraft? Find(Guid id) => All.FirstOrDefault(d => d.Id == id);

    /// <summary>Adds <paramref name="draft"/>, or puts it in the place of the one with its id.</summary>
    /// <exception cref="DraftsNotSavedException">It is not on disk; nothing changed.</exception>
    public void Save(CommentDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Change(drafts => Put(drafts, draft), [draft.Id]);
    }

    /// <summary>
    /// Adds the text of a message that failed to send. It is held until the app closes also when the disk does not take it;
    /// false then.
    /// </summary>
    public bool Keep(CommentDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var written = true;
        lock (_gate)
        {
            ReadIfChanged();
            var next = new List<CommentDraft>(_drafts);
            Put(next, draft);
            try
            {
                Write(next);
            }
            catch (DraftsNotSavedException)
            {
                _unwritten[draft.Id] = draft;
                written = false;
            }

            _drafts = next;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return written;
    }

    /// <summary>Deletes a draft the user discards.</summary>
    /// <exception cref="DraftsNotSavedException">It is still on disk; nothing changed.</exception>
    public void Discard(params IReadOnlyCollection<Guid> ids) => Change(drafts => drafts.RemoveAll(d => ids.Contains(d.Id)), ids);

    /// <summary>
    /// Marks a draft as being sent, on disk, before its request goes out. Refuses one that is not
    /// <see cref="CommentDraftState.Kept"/>: it may have arrived already.
    /// </summary>
    /// <returns>The draft marked, or null when it must not be sent (gone, or not known whether it arrived).</returns>
    /// <exception cref="DraftsNotSavedException">The mark is not on disk: the request must not go out.</exception>
    public CommentDraft? BeginSending(Guid id, string sentText, bool onFile, int? line = null, IReadOnlyList<SentComment>? notThis = null, bool knowsOthers = false)
    {
        CommentDraft? marked = null;
        Change(
            drafts =>
            {
                if (drafts.Find(d => d.Id == id) is { State: CommentDraftState.Kept } draft)
                {
                    marked = draft with
                    {
                        State = CommentDraftState.Sending,
                        Sends = [.. draft.Sends, new DraftSend(sentText, _time.GetUtcNow(), draft.Kind, draft.ThreadId, line, onFile, notThis ?? [], knowsOthers)],
                        Refusal = null,
                    };
                    Put(drafts, marked);
                    _sending.Add(id);
                }
            },
            [],
            onFailure: () => _sending.Remove(id));
        return marked;
    }

    /// <summary>
    /// It arrived: the draft is gone, whether or not the disk takes that now. <paramref name="became"/> is not what became
    /// of another draft with the same text (null: its number could not be read).
    /// </summary>
    public void Published(Guid id, SentComment? became = null) => Settle(id, null, became);

    /// <summary>A comment of <paramref name="author"/> with <paramref name="sentText"/> was sent that was no draft: it is not what became of one.</summary>
    public void SentDirectly(Guid? author, Guid repositoryId, int pullRequestId, string sentText)
    {
        lock (_gate)
        {
            ReadIfChanged();
            var next = new List<CommentDraft>(_drafts);
            var touched = TellOthers(next, author, repositoryId, pullRequestId, sentText, null);
            if (touched.Count == 0)
            {
                return;
            }

            WriteSettled(next, touched);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Azure DevOps did not take it: a draft again, with the reason. What was sent before without a clear answer stays known.</summary>
    public void Refused(Guid id, string reason) => Settle(id, d => d with
    {
        State = CommentDraftState.Kept,
        Refusal = reason,
        Sends = [.. d.Sends.SkipLast(1)],
    });

    /// <summary>No clear answer: it may have arrived.</summary>
    public void Unanswered(Guid id) => Settle(id, d => d with { State = CommentDraftState.Unknown });

    /// <summary>Deletes the connection's file and the ones set aside; false when one is still there.</summary>
    public bool DeleteAll()
    {
        var deleted = true;
        lock (_gate)
        {
            Deletions++;
            foreach (var file in Files())
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    deleted = false;
                }
            }

            // What could not be deleted is read again, so the app never says fewer than there are.
            _drafts = [];
            _sending.Clear();
            _unwritten.Clear();
            _stamp = null;
            _blocked = null;
            SetAside = null;
            _read = false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return deleted;
    }

    /// <summary>Whether a file set aside is still there: Disconnect deletes it with the drafts.</summary>
    public bool HasSetAside => Files().Any(f => !string.Equals(f, _path, StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));

    private string[] Files()
    {
        if (_path is null)
        {
            return [];
        }

        try
        {
            var folder = Path.GetDirectoryName(_path)!;
            return Directory.Exists(folder) ? Directory.GetFiles(folder, Path.GetFileNameWithoutExtension(_path) + ".*") : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void Put(List<CommentDraft> drafts, CommentDraft draft)
    {
        var at = drafts.FindIndex(d => d.Id == draft.Id);
        if (at < 0)
        {
            drafts.Add(draft);
        }
        else
        {
            drafts[at] = draft;
        }
    }

    private void Change(Action<List<CommentDraft>> change, IReadOnlyCollection<Guid> touched, Action? onFailure = null)
    {
        lock (_gate)
        {
            ReadIfChanged();
            if (touched.Any(_sending.Contains))
            {
                throw new DraftsNotSavedException("The draft is being sent now.");
            }

            var next = new List<CommentDraft>(_drafts);
            change(next);

            if (next.SequenceEqual(_drafts))
            {
                return;
            }

            try
            {
                Write(next);
            }
            catch
            {
                onFailure?.Invoke();
                throw;
            }

            _drafts = next;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // What an answer changed holds in this run also when the disk does not take it.
    private void Settle(Guid id, Func<CommentDraft, CommentDraft>? change, SentComment? became = null)
    {
        lock (_gate)
        {
            ReadIfChanged();
            _sending.Remove(id);
            var next = new List<CommentDraft>(_drafts);
            var before = next.Find(d => d.Id == id);
            var settled = before is null ? null : change?.Invoke(before);
            var touched = new Dictionary<Guid, CommentDraft?>();
            if (settled is null)
            {
                next.RemoveAll(d => d.Id == id);
                if (before is { Sends: [.., var sent] })
                {
                    touched = TellOthers(next, before.AuthorId, before.RepositoryId, before.PullRequestId, sent.Text, became);
                }
            }
            else
            {
                Put(next, settled);
            }

            touched[id] = settled;
            WriteSettled(next, touched);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The person's drafts sent with the same text on the same pull request, whose answer is not known: that comment is not theirs.
    private static Dictionary<Guid, CommentDraft?> TellOthers(List<CommentDraft> drafts, Guid? author, Guid repositoryId, int pullRequestId, string sentText, SentComment? comment)
    {
        bool IsSame(DraftSend send) => string.Equals(send.Text, sentText, StringComparison.Ordinal);
        var touched = new Dictionary<Guid, CommentDraft?>();
        foreach (var other in drafts.Where(d => d.IsFor(author) && d.RepositoryId == repositoryId && d.PullRequestId == pullRequestId && d.Sends.Any(IsSame)).ToList())
        {
            var told = other with
            {
                Sends = [.. other.Sends.Select(s => !IsSame(s) ? s : comment is null ? s with { KnowsOthers = false } : s with { NotThis = [.. s.NotThis, comment] })],
            };
            touched[other.Id] = told;
            Put(drafts, told);
        }

        return touched;
    }

    private void WriteSettled(List<CommentDraft> next, Dictionary<Guid, CommentDraft?> touched)
    {
        try
        {
            Write(next);
        }
        catch (DraftsNotSavedException)
        {
            foreach (var (id, settled) in touched)
            {
                _unwritten[id] = settled;
            }

            _log.Warning("drafts", "What became of a draft that was sent could not be written; it reads as unknown after a restart.");
        }

        _drafts = next;
    }

    // Another window of the app may have written the file: read again when it is not as this one left it. A file that is
    // gone keeps what is in memory, which the next change writes.
    private void ReadIfChanged()
    {
        if (_path is null || (_read && (Stamp() is not { } now || now == _stamp)))
        {
            return;
        }

        _read = true;
        _blocked = null;
        try
        {
            if (Stamp() is not { } stamp)
            {
                return;
            }

            DraftsFile? file;
            using (var stream = File.OpenRead(_path))
            {
                file = Parse(stream);
            }

            if (file is { Version: > DraftsFile.CurrentVersion })
            {
                _blocked = "Your drafts were saved by a newer version of the app. This version cannot show them and leaves them as they are; it saves no drafts.";
                _read = false;
            }
            else if (file?.Drafts is { } drafts && drafts.All(IsWhole))
            {
                _drafts = [.. drafts.Select(d => d.State == CommentDraftState.Sending && !_sending.Contains(d.Id) ? d with { State = CommentDraftState.Unknown } : d)];
                foreach (var (id, settled) in _unwritten)
                {
                    if (settled is null)
                    {
                        _drafts.RemoveAll(d => d.Id == id);
                    }
                    else
                    {
                        Put(_drafts, settled);
                    }
                }

                _stamp = stamp;
            }
            else
            {
                PutAside();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Held by another program, or no access: tried again at the next use, and never written over.
            _log.Warning("drafts", $"The drafts file could not be opened: {ex.GetType().Name}.");
            _blocked = "The file with your drafts cannot be opened now. Drafts may be missing here, and none can be saved. Another program may be using it.";
            _read = false;
        }
    }

    private static DraftsFile? Parse(FileStream stream)
    {
        try
        {
            return JsonSerializer.Deserialize(stream, DraftsJsonContext.Default.DraftsFile);
        }
        catch (JsonException)
        {
            // A newer version's drafts may not fit today's shape: its number alone decides, and it is left alone.
            stream.Position = 0;
            try
            {
                using var json = JsonDocument.Parse(stream);
                return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("version", out var version)
                    && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var number)
                        ? new DraftsFile(number, null)
                        : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    // A draft the file has only half of would be shown or sent wrong: the file counts as unreadable.
    private static bool IsWhole(CommentDraft? draft) => draft is { Text: not null, Project: not null, Mentions: not null, Sends: not null } && draft.Mentions.All(m => m?.Name is not null) && draft.Sends.All(s => s is { Text: not null, NotThis: not null }) && draft.Id != Guid.Empty && draft.Kind switch
    {
        CommentDraftKind.Reply => draft.ThreadId is not null,
        CommentDraftKind.Line => draft.Lines is { FilePath: not null },
        _ => true,
    };

    private void PutAside()
    {
        var at = _time.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var stem = Path.Combine(Path.GetDirectoryName(_path!)!, $"{Path.GetFileNameWithoutExtension(_path)}.unreadable-{at}");
        var aside = stem + ".json";
        for (var more = 2; File.Exists(aside); more++)
        {
            aside = $"{stem}-{more.ToString(CultureInfo.InvariantCulture)}.json";
        }

        File.Move(_path!, aside);
        _stamp = null;
        SetAside = $"The file with your drafts could not be read. It is kept as {aside}; new drafts go in a new file.";
        _log.Warning("drafts", "The drafts file could not be read and was set aside.");
    }

    private (DateTime At, long Length)? Stamp()
    {
        var file = new FileInfo(_path!);
        return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
    }

    private void Write(List<CommentDraft> drafts)
    {
        if (_path is null)
        {
            return;
        }

        if (_blocked is not null)
        {
            throw new DraftsNotSavedException(_blocked);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, new DraftsFile(DraftsFile.CurrentVersion, drafts), DraftsJsonContext.Default.DraftsFile);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
            _unwritten.Clear();
            _stamp = Stamp();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("drafts", $"The drafts could not be written: {ex.GetType().Name}.");
            throw new DraftsNotSavedException("The draft could not be saved on this computer: the file with your drafts cannot be written now.", ex);
        }
    }
}
