using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>The text is being read: until then there is nothing to change.</summary>
public sealed record EditBeingRead;

/// <summary>It could not be read, so it is not known what would be changed. It can be tried again.</summary>
/// <param name="Problem">Why.</param>
public sealed record EditNotRead(Trouble Problem);

/// <summary>It can be changed and saved.</summary>
/// <param name="Note">What to say beside the text, or null.</param>
public sealed record EditOpen(EditNote? Note = null);

/// <summary>What is said beside the text.</summary>
/// <param name="Title">In a few words.</param>
/// <param name="Text">The rest, whole sentences.</param>
public sealed record EditNote(string Title, string Text);

/// <summary>There is another text than the one that was opened: nothing is saved until the person has decided.</summary>
/// <param name="Theirs">What it says now, as it was read.</param>
/// <param name="Text">What that means for the person's own, whole sentences.</param>
/// <param name="By">Who changed it, when that is known and it was not the person; else null.</param>
public sealed record EditOvertaken(string Theirs, string Text, string? By = null)
{
    public string Title => $"{By ?? "It"} {(By is null ? "was changed" : "changed it")} meanwhile";
}

/// <summary>The person decided about the other text. It counts while the screen is open.</summary>
/// <param name="IsTheirsInBox">The other text is in the box; else their own is, and takes the place of the other when it is saved.</param>
public sealed record EditChosen(bool IsTheirsInBox)
{
    public EditNote Note => IsTheirsInBox
        ? new("The new text is in the box", "Nothing is saved. What you typed is kept until this is saved.")
        : new("Your text takes its place", "Nothing is saved yet. Save puts yours in place of the text there now, and nothing of that one stays.");
}

/// <summary>It was deleted, or cannot be changed any more: what was typed is there to copy.</summary>
/// <param name="Reason">Why, a whole sentence.</param>
public sealed record EditOver(string Reason);

/// <summary>Where the change of a text is.</summary>
public union EditStage(EditBeingRead, EditNotRead, EditOpen, EditOvertaken, EditChosen, EditOver);

/// <summary>
/// The change of a text that <see cref="CommentPage"/> has in its box: an own comment, a long text of a work item, or the description of a pull request. Azure DevOps has
/// no version to test for a comment or a description, so the text is read right before the one request that changes it, and nothing is sent over another text than the one the person
/// has seen (<see cref="EditRules"/>, the desktop's rules). Never sent twice: after no answer it is read what is there.
/// </summary>
public sealed class CommentEdit
{
    private readonly IEditedText _there;
    private readonly TextMentions _writing;
    private readonly CommentImages _images;
    private readonly KeptTexts _texts;
    private readonly KeptFor _item;

    // The text there that the person has seen: what the last read must still give.
    private string _began = string.Empty;

    // The text there that the box was written from. It is kept with it: another one there is asked about after each opening.
    private string _from = string.Empty;
    private IReadOnlyList<EarlierText> _earlier = [];
    private bool _isReading;

    // Ends with each read of the comment, once its text is in the box.
    private readonly TaskCompletionSource _awaited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _read = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal CommentEdit(IEditedText there, TextMentions writing, CommentImages images, KeptTexts texts, KeptFor item)
    {
        (_there, _writing, _images, _texts, _item) = (there, writing, images, texts, item);
        TakeKept();
    }

    public EditStage Stage { get; private set; } = new EditBeingRead();

    /// <summary>How the text is called.</summary>
    public EditWords Words => _there.Words;

    /// <summary>The text can be typed in: there is one, and it can still be saved or is asked about.</summary>
    public bool CanType => Stage is EditOpen or EditOvertaken or EditChosen;

    /// <summary>It says something else than the comment does, and can go there.</summary>
    internal bool CanSave => Stage is EditOpen or EditChosen && !string.IsNullOrWhiteSpace(_writing.Sent) && !EditRules.SaysTheSame(Mine, _began) && TooLong is null;

    /// <summary>How long it is of how much is allowed; null for a text without a limit.</summary>
    public string? Length => CanType && _there.MaxLength is { } max ? EditRules.LengthText(LengthToSend, max) : null;

    /// <summary>Why it cannot be saved for its length, a whole sentence, or null.</summary>
    public string? TooLong => CanType && _there.MaxLength is { } max ? EditRules.TooLong(LengthToSend, max) : null;

    // As it is sent: people by their ids, images with their addresses, and lines that end as they did.
    private int LengthToSend => TextChanges.WithEndingsOf(_images.WithRoom(_writing.Sent, _there.AddressLengthOf), _began).Length;

    /// <summary>An earlier text of the person gave way to the one in the box, and can be brought back.</summary>
    public bool HasEarlier => _earlier.Count > 0 && Stage is EditOpen or EditChosen;

    /// <summary>A text of the person's own is kept that is not saved: it can be saved, or given up.</summary>
    public bool HasOwn => _texts.Find(_item) is not null;

    /// <summary>What saving does besides: who is new in the text, and that it is seen to be edited.</summary>
    internal string Consequence => _writing.NewPeople(_began, _writing.Sent) switch
    {
        NewNames { Names: [] } => Words.Note,
        NewNames { Names: var names } => $"{WordText.Capital(WordText.Join([.. names]))} may be notified. {Words.Note}",
        NamesNotRead => $"Whom it names could not be read: they may be notified. {Words.Note}",
    };

    // With the address of each image that is in Azure DevOps already.
    private string Mine => _images.WithAddresses(_writing.Sent);

    // ---- Opening ----

    /// <summary>What is kept of it is in the box, or nothing yet.</summary>
    internal void TakeKept()
    {
        if (_texts.Find(_item) is not { } kept)
        {
            (_from, _earlier) = (string.Empty, []);
            _images.Take([]);
            _writing.Restore(string.Empty, []);
            return;
        }

        (_from, _earlier) = (kept.Edit?.From ?? string.Empty, kept.Edit?.Earlier ?? []);
        _images.Take(kept.Images);
        Put(kept.Text, kept.People);

        // Not of what the person typed: an image that is only named there is still to be told.
        foreach (var there in _earlier.Select(e => e.From).Prepend(_from))
        {
            _images.WasThere(there);
        }
    }

    /// <summary>The screen was closed: what was decided in it does not count any more, and the comment is read again.</summary>
    internal void Forget() => Stage = new EditBeingRead();

    /// <summary>
    /// Waits until the comment was read, and says why no image can come into its text now, a whole sentence; null when one can. Until then
    /// the box is empty or has an older text: an image in it would look like the person's whole comment.
    /// </summary>
    internal async Task<string?> WhyNoImageAsync(CancellationToken calledOff)
    {
        while (Stage is EditBeingRead)
        {
            var read = _read;
            if (read.Task.IsCompleted)
            {
                _read = read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            if (Stage is EditBeingRead)
            {
                _awaited.TrySetResult();
                await read.Task.WaitAsync(calledOff);
            }
        }

        return WhyNoImage;
    }

    /// <summary>Done when an image waits for the text; for tests.</summary>
    internal Task Awaited => _awaited.Task;

    /// <summary>The same as it is now.</summary>
    internal string? WhyNoImage => Stage switch
    {
        EditOpen or EditChosen => null,
        EditBeingRead or EditNotRead => $"{Words.What} has to be read first. Add it again when its text is there.",
        EditOvertaken => $"{Words.What} was changed meanwhile. Decide about that first, and add it again.",
        EditOver over => over.Reason,
    };

    /// <summary>Reads the comment, when that is not done.</summary>
    /// <param name="readNames">Reads who the item's texts name, for a comment that names somebody not known yet.</param>
    /// <param name="isOpen">Whether the screen still waits for it; asked after the read.</param>
    /// <param name="opened">Runs in the same step that puts the text into the box: a screen drawn later must not find one without the other.</param>
    /// <returns>Whether the box may have another text.</returns>
    internal async Task<bool> OpenAsync(Func<Task> readNames, Func<bool> isOpen, Action opened)
    {
        if (_isReading || Stage is not (EditBeingRead or EditNotRead))
        {
            return false;
        }

        (Stage, _isReading) = (new EditBeingRead(), true);
        try
        {
            var read = await _there.ReadAsync();
            if (read is TextFound named && _writing.Unnamed(named.Text).Count > 0)
            {
                await readNames();
            }

            if (!isOpen())
            {
                return false;
            }

            TakeKept();
            switch (read)
            {
                case TextFound found:
                    Begin(found.Text);
                    break;
                case TextGone gone:
                    Stage = new EditOver(gone.Reason);
                    break;
                case TextLocked locked:
                    Stage = new EditOver(locked.Reason);
                    break;
                case TextNotRead unread:
                    Stage = new EditNotRead(_there.TroubleOf(unread));
                    break;
            }

            opened();
            return true;
        }
        finally
        {
            _isReading = false;
            _read.TrySetResult();
        }
    }

    /// <summary>What was stored could only be read now. It comes into the box unless something else was typed there.</summary>
    internal void TakeLate()
    {
        if (Stage is EditOpen && EditRules.SaysTheSame(_writing.Sent, _from) && _texts.Find(_item) is not null)
        {
            var there = _began;
            TakeKept();
            Begin(there);
        }
        else if (Stage is EditBeingRead or EditNotRead)
        {
            TakeKept();
        }
    }

    // The comment says this, and what was kept of it, if anything, is in the box.
    private void Begin(string there)
    {
        _images.WasThere(there);
        var kept = _texts.Find(_item);
        if (kept is null || EditRules.SaysTheSame(there, Mine))
        {
            if (kept is not null)
            {
                _texts.Keep(_item, null);
                _images.Take([]);
            }

            (_began, _from, _earlier) = (there, there, []);
            _writing.Show(there);
            Stage = new EditOpen(kept?.MayHaveBeenSent == true ? new EditNote("Your change was saved", $"{Words.What} says what you wrote.") : null);
            return;
        }

        if (LineBreaks.AreSame(there, _from))
        {
            _began = there;
            Stage = new EditOpen(kept.MayHaveBeenSent ? _noAnswer : new EditNote("Your text from before is back", "It was not saved then."));
            return;
        }

        _began = _from;
        Stage = new EditOvertaken(there, kept.MayHaveBeenSent
            ? "Your text from before is still here. There was no clear answer when you saved it, so it may have been there before this one."
            : "Your text from before is still here. Nothing was saved.", _there.ChangedBy);
    }

    private void Put(string text, IReadOnlyList<KeptPerson> people) =>
        _writing.Restore(text, [.. people.Select(p => new MentionRange(p.At, p.Name.Length + 1, p.Id, p.Name))]);

    // ---- What is kept ----

    /// <summary>
    /// Keeps what is in the box with what it was written from. A text that says what it was written from is none: then the one that
    /// gave way to it is kept in its place.
    /// </summary>
    internal void Keep()
    {
        var now = Now(_texts.Find(_item)?.MayHaveBeenSent == true);
        var isNone = string.IsNullOrWhiteSpace(now.Text) || EditRules.SaysTheSame(_writing.Sent, _from);
        _texts.Keep(_item, !isNone || (now.Images.Count > 0 && _earlier.Count == 0) ? now : now.Under);
    }

    private KeptText Now(bool mayHaveBeenSent) => new(_writing.Session.Draft.Text, mayHaveBeenSent)
    {
        People = People(),
        Images = _images.Kept,
        Edit = new KeptEdit(_from) { Earlier = _earlier },
    };

    private IReadOnlyList<KeptPerson> People() => [.. _writing.Session.Draft.Ranges.Select(r => new KeptPerson(r.Start, r.Id, r.Name))];

    private void Unsure(bool mayHaveBeenSent)
    {
        // Gone meanwhile: the phone was disconnected, and nothing is kept again.
        if (_texts.Find(_item) is { } kept)
        {
            _texts.Keep(_item, kept with { MayHaveBeenSent = mayHaveBeenSent });
        }
    }

    // ---- The other text ----

    /// <summary>The other text goes into the box, and the person's own is kept beneath it. Sends nothing.</summary>
    internal void UseTheirs()
    {
        if (Stage is EditOvertaken { Theirs: var theirs })
        {
            _earlier = WithMine(_earlier);
            (_began, _from) = (theirs, theirs);
            _writing.Show(theirs);
            Stage = new EditChosen(IsTheirsInBox: true);
            Keep();
        }
    }

    /// <summary>The person's own text stays in the box and may take the place of the other. Sends nothing.</summary>
    internal void KeepMine()
    {
        if (Stage is EditOvertaken { Theirs: var theirs })
        {
            _began = theirs;
            Stage = new EditChosen(IsTheirsInBox: false);
        }
    }

    /// <summary>The person's text that gave way last is in the box again, and what is there now is kept in its place.</summary>
    internal void BringBack()
    {
        if (HasEarlier && _earlier is [var first, ..])
        {
            _earlier = WithMine([.. _earlier.Skip(1)]);
            _from = first.From;
            Put(first.Text, first.People);
            Stage = LineBreaks.AreSame(_from, _began) ? new EditOpen() : new EditChosen(IsTheirsInBox: false);
            Keep();
        }
    }

    private IReadOnlyList<EarlierText> WithMine(IReadOnlyList<EarlierText> others)
    {
        var text = _writing.Session.Draft.Text;
        return string.IsNullOrWhiteSpace(text) || EditRules.SaysTheSame(_writing.Sent, _from) ? others : [new EarlierText(text, _from) { People = People() }, .. others];
    }

    // ---- Saving ----

    /// <summary>
    /// Saves it, once: first on the phone, then the reads, the comment's own last, then the one request. <see cref="Stage"/> says what
    /// the person has to know besides.
    /// </summary>
    /// <param name="upload">Uploads the images the text shows; gives why that did not go through, or null.</param>
    /// <param name="notStored">What to say when the phone cannot store it.</param>
    internal async Task<SendResult> SaveAsync(Func<Task<SendResult?>> upload, Func<SendResult> notStored)
    {
        var wasUnsure = _texts.Find(_item)?.MayHaveBeenSent == true;
        var wasSent = false;
        try
        {
            var result = await SaveOnceAsync(upload, notStored, wasUnsure, () => wasSent = true);
            wasSent &= result.Outcome == SendOutcome.MayHaveBeenSent;
            return !wasUnsure || result.Outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile ? result
                : result with { Text = $"{result.Text} {EarlierTry}" };
        }
        finally
        {
            // Nothing went out, or the answer said no. An earlier try may still arrive.
            if (!wasSent)
            {
                Unsure(wasUnsure);
            }
        }
    }

    private async Task<SendResult> SaveOnceAsync(Func<Task<SendResult?>> upload, Func<SendResult> notStored, bool wasUnsure, Action goesOut)
    {
        // No image goes to Azure DevOps for a text that cannot be saved.
        if (_images.NextToUpload is not null && await CheckAsync(_began, wasUnsure) is EditStopped stopped)
        {
            return stopped.Result;
        }

        if (await upload() is { } problem)
        {
            return problem;
        }

        _texts.Keep(_item, Now(mayHaveBeenSent: true));
        if (!await Task.Run(_texts.Flush))
        {
            return notStored();
        }

        var text = Mine;
        switch (await CheckAsync(text, wasUnsure))
        {
            case EditStopped no:
                return no.Result;
            case EditIsThere:
                return Saved();
            case EditCanGo { There: var there }:
                // Its lines may end in another way than when it was opened; those nobody touched stay as they are.
                _began = there;
                text = TextChanges.WithEndingsOf(text, there);
                break;
        }

        if (_texts.Find(_item) is null)
        {
            return new SendResult(SendOutcome.NotSent, "The phone was disconnected meanwhile, so the text was not saved.");
        }

        // Counted before too, with addresses of the length they were expected to have.
        if (_there.MaxLength is { } max && EditRules.TooLong(text.Length, max) is { } tooLong)
        {
            return new SendResult(SendOutcome.NotSent, $"{tooLong} {_images.Uploaded switch { null => "Nothing was sent.", var there => $"The text was not saved. {there}" }}");
        }

        goesOut();
        return await _there.SendAsync(text) switch
        {
            SendIsBusy => new SendResult(SendOutcome.NotSent, CommentPage.IsBusyWords),
            CommentChanged { Result.Outcome: SendOutcome.Sent, Text: null } => await LookAsync(text, "Azure DevOps did not say what it saved"),
            CommentChanged { Result.Outcome: SendOutcome.Sent, Text: { } answered } => EditRules.IsAnother(answered, text)
                ? await LookAsync(text, "Azure DevOps answered with another text than was sent")
                : Saved(),
            CommentChanged { Result.Outcome: SendOutcome.MayHaveBeenSent } => await LookAsync(text, "There was no clear answer when you saved"),
            CommentChanged { Result: { Outcome: SendOutcome.ChangedMeanwhile or SendOutcome.Rejected } no } => await LookAfterNoAsync(no, text, wasUnsure),
            CommentChanged { Result: var result } => result,
        };
    }

    private async Task<EditPass> CheckAsync(string text, bool wasUnsure)
    {
        return EditRules.Compare(await _there.ReadToSendAsync(), _began, text) switch
        {
            EditCanGo can => can,
            EditIsThere there => there,
            EditIsBehind behind => Stop(OvertakenBy(behind, wasUnsure), new SendResult(SendOutcome.ChangedMeanwhile, $"{Words.What} was changed meanwhile.")),
            TextGone gone => Stop(new EditOver(gone.Reason), new SendResult(SendOutcome.ChangedMeanwhile, gone.Reason)),
            TextLocked locked => Stop(new EditOver(locked.Reason), new SendResult(SendOutcome.ChangedMeanwhile, locked.Reason)),
            TextNotRead unread => new EditStopped(NotRead(_there.TroubleOf(unread))),
        };

        SendResult NotRead(Trouble trouble) => new(
            trouble.Kind == TroubleKind.TokenRefused ? SendOutcome.TokenRefused : SendOutcome.NotSent, $"What {Words.It} says now could not be read, so {_images.Uploaded switch { null => "nothing was sent.", var there => $"the text was not saved. {there}" }} {trouble.Text}");
    }

    private EditStopped Stop(EditStage stage, SendResult result)
    {
        Stage = stage;
        return new EditStopped(result);
    }

    private EditOvertaken OvertakenBy(EditIsBehind behind, bool wasUnsure) => new(
        behind.Theirs, $"Your text is still here. {(wasUnsure ? $"This time nothing was saved. {EarlierTry}" : "Nothing was saved.")}", _there.ChangedBy);

    // Azure DevOps said no because of what is there now, or for a reason of its own: what is there tells which. Nothing is sent again.
    private async Task<SendResult> LookAfterNoAsync(SendResult no, string text, bool wasUnsure)
    {
        var now = EditRules.Compare(await _there.ReadAsync(), _began, text);
        return no.Outcome == SendOutcome.Rejected && now is EditCanGo or TextNotRead ? no : now switch
        {
            EditIsThere => Saved(),
            EditCanGo => new SendResult(SendOutcome.NotSent, _there.IsNewerThanSent
                ? $"Something else of {Words.Item} was changed at the same moment, so nothing was saved. Your text can still be saved: try again."
                : $"Azure DevOps refused it, although {Words.Item} is as it was. Your text is kept."),
            EditIsBehind behind => Meanwhile(OvertakenBy(behind, wasUnsure)),
            TextGone gone => Meanwhile(new EditOver(gone.Reason)),
            TextLocked locked => Meanwhile(new EditOver(locked.Reason)),
            TextNotRead unread => new SendResult(
                SendOutcome.NotSent, $"Azure DevOps refused it, so nothing was saved, and {Words.Item} could not be read again. Your text is kept. {_there.TroubleOf(unread).Text}"),
        };

        SendResult Meanwhile(EditStage stage)
        {
            Stage = stage;
            return new SendResult(SendOutcome.ChangedMeanwhile);
        }
    }

    // What was saved is not known, so what is there says it, and what was typed stays until then. Nothing is sent again here,
    // whatever it finds: the request may still arrive after this read.
    private async Task<SendResult> LookAsync(string text, string why)
    {
        switch (EditRules.Compare(await _there.ReadAsync(), _began, text))
        {
            case EditIsThere:
                return Saved();
            case EditCanGo:
                Stage = new EditOpen(_noAnswer);
                break;
            case EditIsBehind behind:
                Stage = new EditOvertaken(behind.Theirs, $"{why}, and {Words.It} is now neither the old one nor yours. Your text is still here.", _there.ChangedBy);
                break;
            case TextGone gone:
                Stage = new EditOver(gone.Reason);
                break;
            case TextLocked locked:
                Stage = new EditOver(locked.Reason);
                break;
            case TextNotRead:
                Stage = new EditOpen(new EditNote(
                    "Not known whether it was saved", $"There was no clear answer, and {Words.It} could not be read again. Your text is kept, and Save first reads what is there."));
                break;
        }

        return new SendResult(SendOutcome.MayHaveBeenSent);
    }

    // The next opening reads it.
    private SendResult Saved()
    {
        _texts.Keep(_item, null);
        TakeKept();
        Forget();
        return new SendResult(SendOutcome.Sent);
    }

    private static readonly EditNote _noAnswer = new(
        "There was no clear answer", "Azure DevOps still has the old text. Yours was not sent again: it may arrive late, or Save sends it.");

    private const string EarlierTry = "There was no clear answer to an earlier try, which may have arrived.";
}

/// <summary>Nothing is sent.</summary>
/// <param name="Result">What the person is told of it.</param>
internal sealed record EditStopped(SendResult Result);

/// <summary>What the reads right before a send say.</summary>
internal union EditPass(EditCanGo, EditIsThere, EditStopped);
