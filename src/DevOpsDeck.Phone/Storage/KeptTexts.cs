using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.Phone.Storage;

/// <summary>What a kept text was written on, and by whom: another person or organisation never sees it.</summary>
/// <param name="Organisation">The organisation's address.</param>
/// <param name="User">Who the token belongs to; null when it is not known.</param>
/// <param name="ProjectId">The connected project.</param>
/// <param name="On">A work item, a pull request or an approval.</param>
/// <param name="Id">Its number; 0 for an approval.</param>
/// <param name="Approval">The approval's id; null for the others.</param>
/// <param name="Edit">The own comment that it changes; null for a new one.</param>
/// <param name="Field">The long text of the work item that it changes, by its field; null for a comment.</param>
public sealed record KeptFor(string Organisation, Guid? User, Guid ProjectId, CommentOn On, int Id, Guid? Approval = null, OwnComment? Edit = null, string? Field = null);

/// <summary>A text that was written and is not known to be sent.</summary>
/// <param name="Text">The text.</param>
/// <param name="MayHaveBeenSent">It was sent and no answer came, or the app was stopped before one did.</param>
public sealed record KeptText(string Text, bool MayHaveBeenSent = false)
{
    /// <summary>The people chosen in it. Of the same moment as the text: each counts only where it has exactly their name.</summary>
    public IReadOnlyList<KeptPerson> People { get; init; } = [];

    /// <summary>The images added to it, in that order, whether or not it shows them.</summary>
    public IReadOnlyList<KeptImage> Images { get; init; } = [];

    /// <summary>What it was written from, when it changes a comment that is there; null for a new one.</summary>
    public KeptEdit? Edit { get; init; }

    /// <summary>What is kept once this is not needed any more: the text it took the place of, with the images, or null.</summary>
    internal KeptText? Under => Edit?.Under(Images);

    public bool Equals(KeptText? other) =>
        other is not null && Text == other.Text && MayHaveBeenSent == other.MayHaveBeenSent && People.SequenceEqual(other.People) && Images.SequenceEqual(other.Images)
        && Equals(Edit, other.Edit);

    public override int GetHashCode() => HashCode.Combine(Text, MayHaveBeenSent, People.Count, Images.Count);
}

/// <summary>
/// What a text that changes another was written from. What the person decided about somebody's change in between is not in it:
/// that counts while the screen is open, and is asked again after it.
/// </summary>
/// <param name="From">The text there then, as Azure DevOps had it.</param>
public sealed record KeptEdit(string From)
{
    /// <summary>Texts of the person that gave way to a newer one of the comment, the last first. They go when one is saved.</summary>
    public IReadOnlyList<EarlierText> Earlier { get; init; } = [];

    /// <summary>The first of <see cref="Earlier"/> in place of the text, or null.</summary>
    internal KeptText? Under(IReadOnlyList<KeptImage> images) =>
        Earlier is [var first, ..] ? new KeptText(first.Text) { People = first.People, Images = images, Edit = new KeptEdit(first.From) { Earlier = [.. Earlier.Skip(1)] } } : null;

    public bool Equals(KeptEdit? other) => other is not null && From == other.From && Earlier.SequenceEqual(other.Earlier);

    public override int GetHashCode() => HashCode.Combine(From, Earlier.Count);
}

/// <summary>A text that was typed and gave way to another.</summary>
/// <param name="Text">The text.</param>
/// <param name="From">The comment's text that it was written from.</param>
public sealed record EarlierText(string Text, string From)
{
    /// <summary>The people chosen in it.</summary>
    public IReadOnlyList<KeptPerson> People { get; init; } = [];

    public bool Equals(EarlierText? other) => other is not null && Text == other.Text && From == other.From && People.SequenceEqual(other.People);

    public override int GetHashCode() => HashCode.Combine(Text, From, People.Count);
}

/// <summary>A person chosen in a kept text.</summary>
/// <param name="At">Where their <c>@Name</c> begins.</param>
/// <param name="Id">Whom Azure DevOps is told.</param>
/// <param name="Name">The name that stands there.</param>
public sealed record KeptPerson(int At, Guid Id, string Name);

/// <summary>
/// The comments that were begun and not sent, one for each item: in memory, and in one file that is encrypted as the token is
/// (<see cref="EncryptedFile"/>). Each stays until it is sent or emptied, and its images as long as it names them
/// (<see cref="KeptImageFiles"/>). Off, nothing is on the phone's storage. Changes come
/// from the UI thread and are written on another one at most every <see cref="SaveAfter"/>; <see cref="Flush"/> writes what is
/// left.
/// </summary>
public sealed class KeptTexts
{
    /// <summary>The most that is lost when the phone stops at once: the app itself writes everything when it is left.</summary>
    public static readonly TimeSpan SaveAfter = TimeSpan.FromSeconds(2);

    // Bound to the file: it is this and nothing else.
    private const string About = "comments that are not sent";

    /// <summary>The most that the images of all comments that are not sent take on the phone.</summary>
    public const long MaxImageBytes = 50 * 1024 * 1024;

    // Null: there is nowhere to keep them, so they are in memory only.
    private readonly EncryptedFile? _file;
    private readonly KeptImageFiles? _images;
    private readonly TimeProvider _time;

    // Held while the file is read or written, never while a person types.
    private readonly Lock _writing = new();
    private readonly Lock _gate = new();

    // Null: emptied or sent, and maybe still in a file that could not be read yet.
    private ImmutableDictionary<KeptFor, KeptText?> _texts = ImmutableDictionary<KeptFor, KeptText?>.Empty;

    // The images that are in no file: not written yet, or not to be.
    private ImmutableDictionary<Guid, ReadOnlyMemory<byte>> _contents = ImmutableDictionary<Guid, ReadOnlyMemory<byte>>.Empty;

    // Images that are stored already, or being stored, and are yet to be named by a text.
    private ImmutableHashSet<Guid> _coming = [];

    // Whose texts may be kept, once it was said: also those of a file that is read later.
    private (string Organisation, Guid? User)? _owner;
    private int _version;
    private int _written;
    private bool _isRead;
    private volatile bool _isUnreadable;
    private bool _isWaiting;

    /// <param name="file">The file they are in; null for none.</param>
    /// <param name="keys">Its keys; null for none.</param>
    /// <param name="time">The clock.</param>
    /// <param name="isOn">Whether they are kept in it. Off, one that is still there is deleted.</param>
    public KeptTexts(string? file, ITokenKeys? keys, TimeProvider time, bool isOn)
    {
        _file = file is null || keys is null ? null : new EncryptedFile(file, keys, "devopsdeck-comments");
        _images = file is null || keys is null ? null : new KeptImageFiles(file + "-images", keys);
        _time = time ?? throw new ArgumentNullException(nameof(time));
        IsOn = isOn && _file is not null;
        if (!IsOn)
        {
            _isRead = true;
            _ = _file?.Delete();
            _ = _images?.DeleteAll();
        }
    }

    /// <summary>They are kept on the phone's storage too.</summary>
    public bool IsOn { get; private set; }

    /// <summary>What is stored could not be read the last time, and may be later. Until then nothing new is stored.</summary>
    public bool IsUnreadable => IsOn && _isUnreadable;

    /// <summary>Raised on the thread that called <see cref="LoadAsync"/>, when it found some.</summary>
    public event Action? Loaded;

    /// <summary>The kept text of an item, or null.</summary>
    public KeptText? Find(KeptFor item)
    {
        lock (_gate)
        {
            return _texts.GetValueOrDefault(item);
        }
    }

    /// <summary>The own comments of an item whose change is kept.</summary>
    /// <param name="item">The item, as for a new comment on it.</param>
    public IReadOnlyList<OwnComment> EditsOn(KeptFor item)
    {
        lock (_gate)
        {
            return [.. _texts.Where(t => t is { Key.Edit: not null, Value: not null } && t.Key with { Edit = null } == item).Select(t => t.Key.Edit!).OrderBy(e => e.Thread).ThenBy(e => e.Id)];
        }
    }

    /// <summary>The long texts of a work item whose change is kept, by their fields.</summary>
    /// <param name="item">The work item, as for a new comment on it.</param>
    public IReadOnlyList<string> FieldsOn(KeptFor item)
    {
        lock (_gate)
        {
            return [.. _texts.Where(t => t is { Key.Field: not null, Value: not null } && t.Key with { Field = null } == item).Select(t => t.Key.Field!).Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>How many there are in a project, of whatever kind.</summary>
    public int CountIn(Guid projectId)
    {
        lock (_gate)
        {
            return _texts.Count(t => t.Value is not null && t.Key.ProjectId == projectId);
        }
    }

    /// <summary>How much the images of all of them take.</summary>
    public long ImageBytes
    {
        get
        {
            lock (_gate)
            {
                return _texts.Values.Sum(t => t?.Images.Sum(i => (long)i.Bytes) ?? 0);
            }
        }
    }

    /// <summary>The content of an image that a kept text names. Reads and decrypts a file: not on the UI thread.</summary>
    public StoredImage ReadImage(Guid id)
    {
        if (Held(id) is { } held)
        {
            return new ImageContent(held);
        }

        // Not while others wait to write: the app may be on its way out.
        var stored = IsOn && _images is not null ? _images.Read(id) : new ImageGone();

        // Taken into memory meanwhile, as they are no longer to be on the phone.
        return stored is ImageContent || Held(id) is not { } late ? stored : new ImageContent(late);
    }

    private ReadOnlyMemory<byte>? Held(Guid id)
    {
        lock (_gate)
        {
            return _contents.TryGetValue(id, out var content) ? content : default(ReadOnlyMemory<byte>?);
        }
    }

    /// <summary>
    /// Stores the content of an image that a text is about to name. Encrypts and writes a file: not on the UI thread. A text can be
    /// kept meanwhile.
    /// </summary>
    /// <returns>False when the phone could not store it, and then nothing of it is left.</returns>
    public bool StoreImage(AddedImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        lock (_gate)
        {
            (_coming, _contents) = (_coming.Add(image.Id), _contents.SetItem(image.Id, image.Content));
        }

        var isStored = !IsOn || _images is null;
        if (!isStored)
        {
            try
            {
                _images!.Write(image.Id, image.Content);
                isStored = true;
            }
            catch (Exception ex) when (EncryptedFile.IsKnown(ex))
            {
            }
        }

        lock (_writing)
        {
            lock (_gate)
            {
                // Turned off meanwhile, it is in memory only; deleted meanwhile, it is nowhere.
                if (isStored && IsOn && _coming.Contains(image.Id))
                {
                    _contents = _contents.Remove(image.Id);
                    return true;
                }
            }

            _ = _images?.Delete(image.Id);
        }

        if (!isStored)
        {
            DropImage(image.Id);
        }

        return isStored;
    }

    /// <summary>No text will name this image.</summary>
    public void DropImage(Guid id)
    {
        lock (_writing)
        {
            lock (_gate)
            {
                _coming = _coming.Remove(id);
                if (Named().Contains(id))
                {
                    return;
                }

                _contents = _contents.Remove(id);
            }

            _ = _images?.Delete(id);
        }
    }

    /// <summary>
    /// Keeps this in place of what was there. Without a text and an image it is nothing to keep. The contents of new images are
    /// there already (<see cref="StoreImage"/>).
    /// </summary>
    /// <param name="item">What it is on.</param>
    /// <param name="text">The text, or null.</param>
    public void Keep(KeptFor item, KeptText? text)
    {
        lock (_gate)
        {
            var next = text is { Text.Length: > 0 } or { Images.Count: > 0 } ? text : null;
            if (Equals(_texts.GetValueOrDefault(item), next) && _texts.ContainsKey(item))
            {
                return;
            }

            _texts = _texts.SetItem(item, next);
            _coming = next is null ? _coming : _coming.Except(next.Images.Select(i => i.Id));
            DropContents();
            _version++;
            if (!IsOn || _isWaiting)
            {
                return;
            }

            _isWaiting = true;
        }

        _ = SaveLaterAsync();
    }

    /// <summary>Reads what is stored, once: not before the person may see the app. What was written meanwhile wins.</summary>
    public async Task LoadAsync()
    {
        if (!IsOn || Volatile.Read(ref _isRead))
        {
            return;
        }

        await Task.Run(() =>
        {
            lock (_writing)
            {
                _ = TryRead();
            }
        });
        Loaded?.Invoke();
    }

    /// <summary>Writes now what is not written yet, on this thread: the app is being left, or a comment is about to be sent.</summary>
    /// <returns>False when something is only in memory, though it should not be.</returns>
    public bool Flush()
    {
        lock (_writing)
        {
            return Write();
        }
    }

    /// <summary>Whether they are on the phone's storage. Off, what was there is deleted, and what is written stays in memory.</summary>
    /// <exception cref="IOException">Android could not delete them.</exception>
    public void Turn(bool on)
    {
        lock (_writing)
        {
            if (IsOn == on || _file is null)
            {
                return;
            }

            if (!on)
            {
                // What is only in the files is still wanted while the app runs. If it cannot be read, it goes all the same.
                _ = TryRead();
                HoldImages();
                IsOn = false;
                Remove();
                return;
            }

            IsOn = true;
            lock (_gate)
            {
                _version++;
            }

            _ = Write();
        }
    }

    /// <summary>Drops what others than this person wrote: the token is another's now.</summary>
    public void KeepOnlyOf(string organisation, Guid? user)
    {
        lock (_writing)
        {
            _owner = (organisation, user);
            _ = TryRead();
            lock (_gate)
            {
                foreach (var item in _texts.Keys.Where(k => !IsOwn(k)))
                {
                    _texts = _texts.SetItem(item, null);
                    _version++;
                }

                DropContents();
            }

            _ = Write();
        }
    }

    /// <summary>
    /// The person gives up what is stored and cannot be read: from now on what is in memory is written in its place. Nothing
    /// happens when it can be read after all.
    /// </summary>
    public void GiveUpStored()
    {
        lock (_writing)
        {
            if (!IsOn || TryRead())
            {
                return;
            }

            _isRead = true;
            _isUnreadable = false;
            lock (_gate)
            {
                _version++;
            }

            // With nothing in memory this deletes the file.
            _ = Write();
        }
    }

    /// <summary>Removes all of it, from memory and from the phone.</summary>
    /// <exception cref="IOException">Android could not delete the file.</exception>
    public void DeleteAll()
    {
        lock (_writing)
        {
            lock (_gate)
            {
                _texts = ImmutableDictionary<KeptFor, KeptText?>.Empty;
                _coming = [];
                DropContents();
                _written = ++_version;
            }

            Remove();
        }
    }

    private bool IsOwn(KeptFor item) =>
        _owner is not { } owner || (item.User == owner.User && string.Equals(item.Organisation, owner.Organisation, StringComparison.OrdinalIgnoreCase));

    private void Remove()
    {
        _isRead = true;
        if (_file?.Delete() == false | _images?.DeleteAll() == false)
        {
            throw new IOException("The phone could not remove the comments that are not sent.");
        }
    }

    // Under _gate.
    private HashSet<Guid> Named() => [.. _coming, .. _texts.Values.SelectMany(t => t?.Images ?? []).Select(i => i.Id)];

    private bool IsNamed(Guid id)
    {
        lock (_gate)
        {
            return Named().Contains(id);
        }
    }

    // Under _gate. The images that no text names any more.
    private void DropContents()
    {
        if (!_contents.IsEmpty)
        {
            _contents = _contents.RemoveRange(_contents.Keys.Except(Named()));
        }
    }

    // Under _writing. All of them in memory, before their files go.
    private void HoldImages()
    {
        HashSet<Guid> named;
        lock (_gate)
        {
            named = [.. Named().Where(id => !_contents.ContainsKey(id))];
        }

        foreach (var id in named)
        {
            if (_images!.Read(id) is ImageContent content)
            {
                lock (_gate)
                {
                    _contents = _contents.SetItem(id, content.Bytes);
                }
            }
        }

        lock (_gate)
        {
            // Sent or emptied meanwhile.
            DropContents();
        }
    }

    // Under _writing, before the texts that name them. What cannot be written stays in memory.
    private bool WriteImages(ImmutableDictionary<Guid, ReadOnlyMemory<byte>> contents)
    {
        var areAll = true;
        foreach (var (id, content) in contents)
        {
            try
            {
                _images!.Write(id, content);
                lock (_gate)
                {
                    _contents = _contents.Remove(id);
                }
            }
            catch (Exception ex) when (EncryptedFile.IsKnown(ex))
            {
                areAll = false;
            }
        }

        return areAll;
    }

    private async Task SaveLaterAsync()
    {
        // Not on the UI thread: it makes a key and writes a file.
        await Task.Delay(SaveAfter, _time).ConfigureAwait(false);
        lock (_gate)
        {
            _isWaiting = false;
        }

        await Task.Run(Flush).ConfigureAwait(false);
    }

    // Under _writing. A file that may be readable later is never written over.
    private bool Write()
    {
        if (!IsOn || _file is null)
        {
            return true;
        }

        ImmutableDictionary<KeptFor, KeptText?> texts;
        ImmutableDictionary<Guid, ReadOnlyMemory<byte>> contents;
        HashSet<Guid> named;
        int version;
        lock (_gate)
        {
            if (_version == _written)
            {
                return true;
            }
        }

        if (!TryRead())
        {
            return false;
        }

        lock (_gate)
        {
            (texts, contents, named, version) = (_texts, _contents.RemoveRange(_coming), Named(), _version);
        }

        // A text without its image is still worth keeping, though not all of it is.
        var areImagesWritten = WriteImages(contents);

        List<StoredText> stored = [.. texts.Where(t => t.Value is not null).Select(t => new StoredText(t.Key, t.Value!))];
        try
        {
            if (stored.Count == 0)
            {
                if (!_file.Delete())
                {
                    return false;
                }
            }
            else
            {
                var plain = JsonSerializer.SerializeToUtf8Bytes(stored, KeptTextsJsonContext.Default.ListStoredText);
                try
                {
                    _file.Write(About, plain);
                }
                finally
                {
                    Array.Clear(plain);
                }
            }
        }
        catch (Exception ex) when (EncryptedFile.IsKnown(ex))
        {
            // A full phone, or one that was locked just now: it is still in memory, and tried again with the next change or when
            // the app is left.
            return false;
        }

        // Now that no stored text names them.
        _ = _images?.KeepOnly(id => named.Contains(id) || IsNamed(id));
        if (areImagesWritten)
        {
            _written = version;
        }

        return areImagesWritten;
    }

    // Under _writing. True when the file is read, or can never be.
    private bool TryRead()
    {
        if (_isRead)
        {
            return true;
        }

        List<StoredText> stored = [];
        try
        {
            if (_file?.Read(About) is { } plain)
            {
                try
                {
                    stored = JsonSerializer.Deserialize(plain, KeptTextsJsonContext.Default.ListStoredText) ?? [];
                }
                finally
                {
                    Array.Clear(plain);
                }
            }
        }
        catch (Exception ex) when (EncryptedFile.IsKnown(ex) || ex is JsonException)
        {
            if (EncryptedFile.MayPass(ex))
            {
                _isUnreadable = true;
                return false;
            }

            // Of another phone or another version, or without its key: nobody can read it any more.
        }

        lock (_gate)
        {
            foreach (var (item, text) in stored.Select(s => (s.For, s.Text)))
            {
                // A text on a kind of thing this build does not know (StoredEnums) goes as another person's does.
                if (!IsOwn(item) || !Enum.IsDefined(item.On))
                {
                    // Written again without it.
                    _version++;
                }
                else if (!_texts.TryGetValue(item, out var newer))
                {
                    _texts = _texts.SetItem(item, text);
                }
                else if (newer is not null && text.MayHaveBeenSent)
                {
                    // Written meanwhile, and that the one before may be there already still counts.
                    _texts = _texts.SetItem(item, newer with { MayHaveBeenSent = true });
                    _version++;
                }
            }
        }

        // Of an app that was stopped between writing an image and its text.
        _ = _images?.KeepOnly(IsNamed);
        _isUnreadable = false;
        Volatile.Write(ref _isRead, true);
        return true;
    }
}

internal sealed record StoredText(KeptFor For, KeptText Text);

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(List<StoredText>))]
internal sealed partial class KeptTextsJsonContext : JsonSerializerContext;
