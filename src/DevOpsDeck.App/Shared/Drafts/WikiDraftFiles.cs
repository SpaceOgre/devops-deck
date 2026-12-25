using System.Text.Json;
using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>
/// Reads the files of <see cref="ConnectionWikiDrafts"/>, and knows which are not to be written now and why: held by another program, or a
/// newer version's. One that is broken is set aside; so is one that could not be opened before what was then written in its page.
/// </summary>
/// <param name="time">The clock, for the name of a file set aside.</param>
/// <param name="log">Gets no text, title or file name of a page.</param>
/// <param name="isKnown">Whether the text of a file, by its name, was read or written before.</param>
internal sealed class WikiDraftFiles(TimeProvider time, IAppLog log, Func<string, bool> isKnown)
{
    // The reads and writes themselves are under the owner's lock of the disk; this one is only for what is asked meanwhile.
    private readonly Lock _gate = new();

    // By the file's name.
    private readonly Dictionary<string, string> _blocked = new(StringComparer.OrdinalIgnoreCase);

    // Those blocked before their text was ever read: what is written in the page meanwhile was not made from it.
    private readonly HashSet<string> _unseen = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _setAside = [];
    private readonly Dictionary<WikiDraftKey, string> _asides = [];

    /// <summary>What is wrong with each file that is, a line each; null when nothing is.</summary>
    public string? Problem
    {
        get
        {
            lock (_gate)
            {
                return _blocked.Count + _setAside.Count == 0 ? null : string.Join('\n', [.. _blocked.Values, .. _setAside]);
            }
        }
    }

    /// <summary>Why the page's file is not to be written over, and where it is; null when it may be.</summary>
    public string? WhyBlocked(WikiDraftKey page)
    {
        lock (_gate)
        {
            return _blocked.GetValueOrDefault(page.FileName);
        }
    }

    public bool IsUnseen(WikiDraftKey page)
    {
        lock (_gate)
        {
            return _unseen.Contains(page.FileName);
        }
    }

    /// <summary>What was set aside in this run for what was then written in the page, and where it is; null: nothing.</summary>
    public string? AsideOf(WikiDraftKey page)
    {
        lock (_gate)
        {
            return _asides.GetValueOrDefault(page);
        }
    }

    public static string PictureOf(string path, string name) => Path.Combine(Path.ChangeExtension(path, null), Path.GetFileName(name));

    /// <summary>Every file is gone.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _blocked.Clear();
            _unseen.Clear();
            _setAside.Clear();
            _asides.Clear();
        }
    }

    /// <summary>A blocked file once more, before a text of now is written there. One that opens and was never read is set aside with its pictures.</summary>
    public void LookAgain(WikiDraftKey page, string path)
    {
        var isUnseen = IsUnseen(page);
        if (!File.Exists(path))
        {
            Free(page.FileName, isRead: true);
            return;
        }

        if (Read(path) is not { } there || !isUnseen)
        {
            return;
        }

        try
        {
            var aside = DraftFiles.PutAside(path, time.GetUtcNow());
            var why = $"A text you wrote for this page before could not be opened while you went on writing. It is kept as {aside}.";
            lock (_gate)
            {
                _asides[page] = why;
                _setAside.Add(why);
            }

            // The page's folder of pictures goes with the text of now.
            foreach (var name in there.Pictures.Where(n => File.Exists(PictureOf(path, n))))
            {
                var picture = PictureOf(aside, name);
                Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
                File.Copy(PictureOf(path, name), picture, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning("drafts", $"A wiki text could not be set aside with all it has: {ex.GetType().Name}.");
            if (File.Exists(path))
            {
                BlockHeld(path);
                lock (_gate)
                {
                    _unseen.Add(page.FileName);
                }
            }
        }
    }

    /// <summary>The file's text; null: it is blocked now, or was set aside.</summary>
    public WikiDraft? Read(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        Free(name, isRead: false);
        try
        {
            switch (Parse(File.ReadAllBytes(path)))
            {
                case { Version: > WikiDraftFile.CurrentVersion }:
                    Block(path, "A wiki text was kept by a newer version of the app. This version cannot show it and leaves it as it is.");
                    return null;
                case { Draft: { Page.Path: not null, Base: not null, Text: not null, Pictures: not null } draft } when draft.Page.FileName == name:
                    Free(name, isRead: true);
                    return draft;
                default:
                    var aside = DraftFiles.PutAside(path, time.GetUtcNow());
                    Free(name, isRead: true);
                    lock (_gate)
                    {
                        _setAside.Add($"A wiki text could not be read. Its file is kept as {aside}.");
                    }

                    log.Warning("drafts", "A wiki text could not be read and was set aside.");
                    return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Held by another program: never written over.
            log.Warning("drafts", $"A wiki text could not be opened: {ex.GetType().Name}.");
            BlockHeld(path);
            return null;
        }
    }

    private void Free(string name, bool isRead)
    {
        lock (_gate)
        {
            _blocked.Remove(name);
            if (isRead)
            {
                _unseen.Remove(name);
            }
        }
    }

    private void BlockHeld(string path) => Block(path, "The file with a wiki text of yours cannot be opened now. Another program may be using it.");

    private void Block(string path, string why)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var isNew = !isKnown(name);
        lock (_gate)
        {
            _blocked[name] = $"{why} It is {path}.";
            if (isNew)
            {
                _unseen.Add(name);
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
}
