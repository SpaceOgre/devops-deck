using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>What an edit's dialog says beside the text: why it was not saved, or that an earlier text is back.</summary>
/// <param name="Title">In a few words.</param>
/// <param name="Detail">The rest, whole sentences.</param>
/// <param name="IsFailure">Something did not go through.</param>
public sealed record EditNotice(string Title, string Detail, bool IsFailure = true)
{
    public StatusKind Status => IsFailure ? StatusKind.Failed : StatusKind.Waiting;
}

/// <summary>The text there is another one than the edit began with.</summary>
/// <param name="Theirs">What it says now, as it was read.</param>
/// <param name="Detail">What that means for the edit, whole sentences.</param>
public sealed record EditConflict(string Theirs, string Detail);

/// <summary>It is being typed, and there is nothing to say.</summary>
public sealed record EditWriting;

/// <summary>The person decided about another text (<see cref="EditConflict"/>): what a save does now.</summary>
/// <param name="IsTheirsInBox">The box holds their text, or what was typed on it; else the person's own.</param>
public sealed record EditDecided(bool IsTheirsInBox)
{
    public EditNotice Notice => IsTheirsInBox
        ? new("Their text is in the box", "Nothing is saved. Ctrl+Z brings yours back, and Save then replaces theirs with it.", IsFailure: false)
        : new("Your text replaces theirs", "Nothing is saved yet. Save puts yours in place of the text there now, and nothing of theirs stays.", IsFailure: false);
}

/// <summary>It was deleted, or cannot be changed any more: no save is possible.</summary>
/// <param name="Reason">Why, a whole sentence.</param>
public sealed record EditClosed(string Reason)
{
    public EditNotice Notice => new("It cannot be saved any more", $"{Reason} Your text is still in the box, to copy.");
}

/// <summary>Where an edit is.</summary>
public union EditState(EditWriting, EditNotice, EditConflict, EditDecided, EditClosed);

/// <summary>
/// One text that is in Azure DevOps and is being changed in a message dialog (<see cref="ActionComment.Edit"/>). Azure DevOps has no version to
/// test for it, so <see cref="SendAsync"/> reads it again right before the one request that changes it, and sends nothing
/// when it is another text than the edit began with. Never sends twice: after no answer it reads what is there. No Avalonia types.
/// </summary>
public sealed partial class MessageEdit : ObservableObject
{
    /// <summary>In the foot of a comment's edit.</summary>
    public const string CommentNote = "Azure DevOps shows that it was edited.";

    private const string NotSaved = "Not saved";
    private const string Empty = "An empty text is not sent.";

    private readonly Func<CancellationToken, Task<TextRead>> _read;
    private readonly Func<string, CancellationToken, Task<string?>> _send;
    private readonly HashSet<string> _images = new(StringComparer.Ordinal);
    private bool _isAnother;

    /// <param name="key">Which text of which organisation, project and person it is: what was typed is kept under it.</param>
    /// <param name="began">The text as read for the edit.</param>
    /// <param name="read">Reads it again.</param>
    /// <param name="send">Changes it, with one request, and gives the text the answer has; null when it has none.</param>
    public MessageEdit(string key, string began, Func<CancellationToken, Task<TextRead>> read, Func<string, CancellationToken, Task<string?>> send)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        Began = began ?? throw new ArgumentNullException(nameof(began));
        _read = read ?? throw new ArgumentNullException(nameof(read));
        _send = send ?? throw new ArgumentNullException(nameof(send));
        Knows(began);
    }

    public string Key { get; }

    /// <summary>What the person has seen of the text there, as it was read: what a read before the send must still give.</summary>
    [ObservableProperty]
    public partial string Began { get; private set; }

    /// <summary>
    /// Read before <c>read</c> each time something is about to be sent: anything but a text says why the edit cannot go on (the
    /// pull request a comment is on was completed). Null: the text's own read says enough.
    /// </summary>
    public Func<CancellationToken, Task<TextRead>>? AlsoRead { get; init; }

    /// <summary>Reads the names of people the pane does not know, by id; null: they stay ids.</summary>
    public Func<IReadOnlyList<Guid>, Task>? ReadNames { get; init; }

    /// <summary>The most characters Azure DevOps takes; null: not said.</summary>
    public int? MaxLength { get; init; }

    /// <summary>In the dialog's foot, for a text without <see cref="MaxLength"/>.</summary>
    public string? Note { get; init; }

    /// <summary>Told the text once Azure DevOps has it: the one it answered with, else the one sent.</summary>
    public Action<string>? Saved { get; init; }

    /// <summary>Where the edit is: one thing at a time.</summary>
    public EditState State
    {
        get;
        private set
        {
            field = value;
            OnPropertyChanged();
        }
    } = new EditWriting();

    /// <summary>The text of somebody else the person decided about: saving takes it away. Null when there was none.</summary>
    public string? GoesAway { get; private set; }

    /// <summary>The image files the texts there named: a line of one that is no image of this edit was there before.</summary>
    internal IReadOnlySet<string> ImagesThere => _images;

    /// <summary>Whether the connection is still the one the dialog was opened for; asked right before the request.</summary>
    internal Func<bool> GoesOn { get; set; } = () => true;

    /// <summary><paramref name="text"/> as it is sent: the lines nobody touched end as they did.</summary>
    public string AsSent(string text) => TextChanges.WithEndingsOf(text, Began);

    /// <summary>Whether <paramref name="text"/> says something else than the text there.</summary>
    public bool IsChanged(string text) => !LineBreaks.AreSame(text, Began);

    /// <summary>Why <paramref name="text"/> cannot be saved now, a whole sentence; null when it can.</summary>
    /// <param name="text">The text, as long as it will be with the addresses of its images.</param>
    public string? Problem(string text) => State switch
    {
        EditClosed => "It can no longer be saved. Copy your text if you need it.",
        EditConflict => "Decide about the other text first.",
        EditWriting or EditNotice or EditDecided => string.IsNullOrWhiteSpace(text) ? Empty : !IsChanged(text) ? "Nothing is changed yet." : TooLong(AsSent(text)),
    };

    /// <summary>For the dialog's foot: how long <paramref name="text"/> is of how much is allowed, else <see cref="Note"/>.</summary>
    public string? FootNote(string text) =>
        MaxLength is { } max ? $"{Number(AsSent(text).Length)} of {Number(max)} characters" : Note;

    private string? TooLong(string sent) =>
        MaxLength is { } max && sent.Length > max ? $"It is {Number(sent.Length)} characters long and can have {Number(max)}." : null;

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    // ---- Somebody else's change ----

    /// <summary>Their text becomes the one the edit goes on from; what is in the box is the dialog's part. Saving compares again.</summary>
    /// <param name="isInBox">Their text is in the box now, not the person's own.</param>
    internal void TakeTheirs(bool isInBox)
    {
        if (State is EditConflict conflict)
        {
            Knows(conflict.Theirs);
            (Began, GoesAway) = (conflict.Theirs, conflict.Theirs);
            State = new EditDecided(isInBox);
        }
    }

    /// <summary>After a decision, Undo or Redo brought the other of the two texts into the box.</summary>
    internal void BoxChanged(bool isTheirsInBox)
    {
        if (State is EditDecided decided && decided.IsTheirsInBox != isTheirsInBox)
        {
            State = new EditDecided(isTheirsInBox);
        }
    }

    /// <summary>
    /// A text written from <paramref name="from"/> in a dialog that was closed goes on. When the text there is another one, that is asked
    /// (again): what was decided about it then is not remembered.
    /// </summary>
    /// <param name="from">The text there that it was written from.</param>
    /// <param name="hasMore">An earlier text of the person is kept too.</param>
    internal void Resume(string from, bool hasMore)
    {
        Knows(from);
        var more = hasMore ? " What you typed before that is kept too, until this is saved." : string.Empty;
        if (LineBreaks.AreSame(from, Began))
        {
            State = new EditNotice("Your text from before is back", $"It was not saved then.{more}", IsFailure: false);
            return;
        }

        var theirs = Began;
        Began = from;
        State = new EditConflict(theirs, $"Your text from before is back in the box, and the text there was changed since. Nothing is saved yet.{more}");
    }

    private void Knows(string text) => _images.UnionWith(ImagePlaces.Others(text, []));

    /// <summary>A list shows another text, or none: reads it, and says what is so. Never closes the dialog or touches what is typed.</summary>
    /// <param name="isOpen">Whether the dialog still waits for the person; asked after the read.</param>
    internal async Task LookAsync(Func<bool> isOpen)
    {
        var began = Began;
        var now = await _read(CancellationToken.None);
        if (!isOpen() || State is EditConflict or EditClosed || began != Began)
        {
            return;
        }

        // Compared with no text of the person's: also a change to just what they typed is worth knowing.
        State = EditRules.Compare(now, Began, Began) switch
        {
            EditIsBehind behind => new EditConflict(behind.Theirs, "Your text is still in the box, and nothing is saved yet."),
            TextGone gone => new EditClosed(gone.Reason),
            TextLocked locked => new EditClosed(locked.Reason),
            EditCanGo or EditIsThere or TextNotRead => State, // it is read again before the send
        };
    }

    // ---- Sending ----

    /// <summary>Throws unless the text there is still the one the edit began with; for what is uploaded before the text.</summary>
    internal async Task EnsureUnchangedAsync(CancellationToken cancellationToken)
    {
        if (await CheckAsync(Began, cancellationToken) is not EditCanGo)
        {
            throw Fail(NotSaved, "The text there is not the one the edit began with, so nothing was sent.", null, beforeWrite: true);
        }
    }

    /// <summary>
    /// Changes the text, once. Returns when Azure DevOps has it; in every other case it throws, with <see cref="State"/> saying why.
    /// </summary>
    internal async Task SendAsync(string text, CancellationToken cancellationToken)
    {
        State = new EditWriting();
        _isAnother = false;
        var saved = AsSent(text);
        if (string.IsNullOrWhiteSpace(saved))
        {
            throw Fail(NotSaved, Empty, null, beforeWrite: true);
        }

        ThrowIfTooLong(saved);
        if (await CheckAsync(saved, cancellationToken) is EditCanGo now)
        {
            Began = now.There; // its lines may end in another way since
            saved = AsSent(text);
            ThrowIfTooLong(saved);
            saved = await SendOnceAsync(saved, cancellationToken);
        }

        Saved?.Invoke(saved);
    }

    /// <summary>What the notice says once it is saved: <paramref name="success"/>, and that Azure DevOps keeps another text when it said so.</summary>
    internal string? Done(string? success) =>
        _isAnother ? $"{success} Azure DevOps answered with another text than was sent: read it through." : success;

    // Too long only now: an address of its images is longer than was expected.
    private void ThrowIfTooLong(string sent)
    {
        if (TooLong(sent) is { } reason)
        {
            throw Fail(NotSaved, reason, null, beforeWrite: true);
        }
    }

    // The one request. Gives the text that is there after it.
    private async Task<string> SendOnceAsync(string sent, CancellationToken cancellationToken)
    {
        try
        {
            if (await _send(sent, cancellationToken) is { } answered)
            {
                // White space at the ends is no other text.
                _isAnother = !LineBreaks.AreSame(answered.Trim(), sent.Trim());
                return answered;
            }
        }
        catch (AdoApiException ex) when (ex.WriteWasAccepted)
        {
            // Taken; only its answer could not be read.
        }
        catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
        {
            throw Fail(NotSaved, $"Azure DevOps did not take the text. {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return await LookAfterNoAnswerAsync(sent, ex);
        }

        return sent;
    }

    // What the text there allows: to send it, or nothing, as it is there already.
    private async Task<EditPass> CheckAsync(string sent, CancellationToken cancellationToken) =>
        EditRules.Compare(await ReadToSendAsync(cancellationToken), Began, sent) switch
        {
            EditCanGo when !GoesOn() => throw new ActionFailedException("The connection changed, so nothing was sent.") { IsBeforeWrite = true },
            EditCanGo now => now,
            EditIsThere there => there,
            EditIsBehind behind => throw Behind(behind, "Nothing was saved. Your text is still in the box."),
            TextGone gone => throw Close(gone.Reason),
            TextLocked locked => throw Close(locked.Reason),
            TextNotRead unread => throw Fail(NotSaved, $"What the text says now could not be read, so nothing was sent. {unread.Reason}", null, beforeWrite: true),
        };

    // The text itself last, right before the send.
    private async Task<TextRead> ReadToSendAsync(CancellationToken cancellationToken)
    {
        if (AlsoRead is { } also)
        {
            var before = await also(cancellationToken);
            if (before is not TextFound)
            {
                return before;
            }
        }

        return await _read(cancellationToken);
    }

    // Gives the text only when it is there. The request may still arrive after this read: that is said, and nothing is sent again.
    private async Task<string> LookAfterNoAnswerAsync(string sent, Exception ex)
    {
        return EditRules.Compare(await _read(CancellationToken.None), Began, sent) switch
        {
            EditIsThere => sent,
            EditCanGo => throw Fail("There was no clear answer", "Azure DevOps still has the old text. Yours was not sent again: it may arrive late, or Save sends it.", ex),
            EditIsBehind behind => throw Lost(Behind(behind, "There was no clear answer to your save, and the text there is now neither the old one nor yours. Your text is still in the box.")),
            TextGone gone => throw Lost(Close(gone.Reason)),
            TextLocked locked => throw Lost(Close(locked.Reason)),
            TextNotRead unread => throw Fail("Not known whether it was saved", $"There was no clear answer, and the text could not be read again. {unread.Reason} Your text is still here, and Save first reads what is there.", ex),
        };

        // The request went out, so it never counts as "not sent".
        ActionFailedException Lost(ActionNotSentException said) => new(said.Message, ex) { ReadAgain = true };
    }

    private ActionNotSentException Behind(EditIsBehind behind, string detail)
    {
        State = new EditConflict(behind.Theirs, detail);
        return new ActionNotSentException($"The text was changed meanwhile. {detail}");
    }

    private ActionNotSentException Close(string reason)
    {
        State = new EditClosed(reason);
        return new ActionNotSentException($"{NotSaved}: {reason}");
    }

    private ActionFailedException Fail(string title, string detail, Exception? inner, bool beforeWrite = false)
    {
        State = new EditNotice(title, detail);
        var message = $"{title}: {detail}";
        return inner is null
            ? new ActionFailedException(message) { IsBeforeWrite = beforeWrite }
            : new ActionFailedException(message, inner) { ReadAgain = inner is not AdoApiException { WriteMayHaveArrived: false } };
    }

    /// <summary>A failure nothing else explained, or more to say about one.</summary>
    internal void Say(string? more) => State = State switch
    {
        EditNotice notice => notice with { Detail = $"{notice.Detail} {more}".TrimEnd() },
        EditWriting or EditDecided => new EditNotice(NotSaved, $"It failed unexpectedly. Your text is still here. {more}".TrimEnd()),
        EditConflict conflict => conflict,
        EditClosed closed => closed,
    };

    /// <summary>The dialog's request: a message that begins with the text there and is saved instead of sent.</summary>
    /// <param name="title">The dialog's title.</param>
    /// <param name="consequence">What saving does, whole sentences.</param>
    /// <param name="request">The request for a text as sent.</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="label">Above the box.</param>
    /// <param name="success">What the notice says once it is saved.</param>
    public ActionRequest Request(string title, string consequence, Func<string, WriteRequest> request, string subject, string label, string success)
    {
        ArgumentNullException.ThrowIfNull(request);
        var action = ActionRequest.ForWriteWithMessage(
            title, consequence, text => request(AsSent(text)), subject, "Save", label, "Markdown works; Enter starts a new line, Ctrl+Enter saves.", SendAsync);
        return action with
        {
            Comment = action.Comment! with { Edit = this },
            SendingMessage = "Saving…",
            SuccessMessage = success,
        };
    }
}

/// <summary>A read before the send that found nothing in the way.</summary>
internal union EditPass(EditCanGo, EditIsThere);
