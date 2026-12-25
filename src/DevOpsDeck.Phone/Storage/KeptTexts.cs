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
public sealed record KeptFor(string Organisation, Guid? User, Guid ProjectId, CommentOn On, int Id, Guid? Approval = null);

/// <summary>A comment that was written and is not known to be sent.</summary>
/// <param name="Text">The text.</param>
/// <param name="MayHaveBeenSent">It was sent and no answer came, or the app was stopped before one did.</param>
public sealed record KeptText(string Text, bool MayHaveBeenSent = false)
{
    /// <summary>The people chosen in it. Of the same moment as the text: each counts only where it has exactly their name.</summary>
    public IReadOnlyList<KeptPerson> People { get; init; } = [];

    public bool Equals(KeptText? other) =>
        other is not null && Text == other.Text && MayHaveBeenSent == other.MayHaveBeenSent && People.SequenceEqual(other.People);

    public override int GetHashCode() => HashCode.Combine(Text, MayHaveBeenSent, People.Count);
}

/// <summary>A person chosen in a kept text.</summary>
/// <param name="At">Where their <c>@Name</c> begins.</param>
/// <param name="Id">Whom Azure DevOps is told.</param>
/// <param name="Name">The name that stands there.</param>
public sealed record KeptPerson(int At, Guid Id, string Name);

/// <summary>
/// The comments that were begun and not sent, one for each item: in memory, and in one file that is encrypted as the token is
/// (<see cref="EncryptedFile"/>). Each stays until it is sent or emptied. Off, nothing is on the phone's storage. Changes come
/// from the UI thread and are written on another one at most every <see cref="SaveAfter"/>; <see cref="Flush"/> writes what is
/// left.
/// </summary>
public sealed class KeptTexts
{
    /// <summary>The most that is lost when the phone stops at once: the app itself writes everything when it is left.</summary>
    public static readonly TimeSpan SaveAfter = TimeSpan.FromSeconds(2);

    // Bound to the file: it is this and nothing else.
    private const string About = "comments that are not sent";

    // Null: there is nowhere to keep them, so they are in memory only.
    private readonly EncryptedFile? _file;
    private readonly TimeProvider _time;

    // Held while the file is read or written, never while a person types.
    private readonly Lock _writing = new();
    private readonly Lock _gate = new();

    // Null: emptied or sent, and maybe still in a file that could not be read yet.
    private ImmutableDictionary<KeptFor, KeptText?> _texts = ImmutableDictionary<KeptFor, KeptText?>.Empty;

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
        _time = time ?? throw new ArgumentNullException(nameof(time));
        IsOn = isOn && _file is not null;
        if (!IsOn)
        {
            _isRead = true;
            _ = _file?.Delete();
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

    /// <summary>Keeps this in place of what was there; an empty text is nothing to keep.</summary>
    public void Keep(KeptFor item, KeptText? text)
    {
        lock (_gate)
        {
            var next = text is { Text.Length: > 0 } ? text : null;
            if (Equals(_texts.GetValueOrDefault(item), next) && _texts.ContainsKey(item))
            {
                return;
            }

            _texts = _texts.SetItem(item, next);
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
                // What is only in the file is still wanted while the app runs. If it cannot be read, it goes all the same.
                _ = TryRead();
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
        if (_file?.Delete() == false)
        {
            throw new IOException("Android could not remove the comments that are not sent.");
        }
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
            (texts, version) = (_texts, _version);
        }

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

        _written = version;
        return true;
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
                if (!IsOwn(item))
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

        _isUnreadable = false;
        Volatile.Write(ref _isRead, true);
        return true;
    }
}

internal sealed record StoredText(KeptFor For, KeptText Text);

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(List<StoredText>))]
internal sealed partial class KeptTextsJsonContext : JsonSerializerContext;
