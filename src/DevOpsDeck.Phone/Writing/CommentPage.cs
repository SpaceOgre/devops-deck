using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// A comment being written on a work item or a pull request, or a text there that is changed (<see cref="Edit"/>). Its text is kept with every change (<see cref="KeptTexts"/>), so
/// closing the screen loses nothing. <see cref="SendAsync"/> is for a tap on the button and nothing else; a comment that is on
/// its way goes on when the screen is closed.
/// <para>A chosen person stands in the text as <c>@Name</c> and is sent as <c>@&lt;GUID&gt;</c>. Whom a name means is kept with
/// the text, and holds only while the name stands there untouched: else it is a name and nothing more, never another person.</para>
/// </summary>
public sealed partial class CommentPage
{
    /// <summary>The most rows the list shows: the next letter finds the others.</summary>
    internal const int MostRows = 30;

    private readonly CommentScreen _screen;
    private readonly WorkItemPage? _workItem;
    private readonly PullRequestPage? _pullRequest;
    private readonly KeptTexts _texts;
    private readonly KeptFor _item;
    private readonly SendStep _send;
    private readonly Action<CommentPage, SendResult> _ended;
    private readonly TextMentions _writing;
    private readonly HeldItems _held;

    // Being changed by the page itself, which says so once when all of it is done.
    private bool _isChanging;
    private bool _isClosed;

    internal CommentPage(CommentScreen screen, WorkItemPage? workItem, PullRequestPage? pullRequest, KeptTexts texts, KeptFor item, SendStep send, MentionLookup suggested, HeldItems held, IMarkdownImages pictures, Action<CommentPage, SendResult> ended, IEditedText? there = null)
    {
        (_screen, _workItem, _pullRequest, _texts, _item, _send, _ended) = (screen, workItem, pullRequest, texts, item, send, ended);
        _held = held;
        var known = IsOnPullRequest ? (IMarkdownMentions)_pullRequest!.Mentions : _workItem!.Mentions;
        _writing = new TextMentions(new TextWriting(suggested with { Items = held, MostRows = MostRows }, known));
        Mentions = new ChosenMentions(_mentions.Draft, known, held);
        Pictures = new CommentPictures(Images, pictures);
        if (there is null)
        {
            TakeKept();
        }
        else
        {
            Edit = new CommentEdit(there, _writing, Images, texts, item);
            BoxChanged(string.Empty);
        }

        Suggestions.PropertyChanged += (_, _) => RaiseChanged();
        _texts.Loaded += OnLoaded;
        _workItem?.Changed += RaiseChanged;
        _pullRequest?.Changed += RaiseChanged;
    }

    public event Action? Changed;

    /// <summary>How the text is called.</summary>
    private (string What, string It, string One) Words => Edit is null ? ("The comment", "the comment", "A comment") : (Edit.Words.What, Edit.Words.It, _screen.Field is null ? "A comment" : "A text");

    private MentionSession _mentions => _writing.Session;

    public CommentScreen Screen => _screen;

    public bool IsOnPullRequest => _pullRequest is not null;

    /// <summary><c>4101</c> or <c>!4821</c>.</summary>
    public string Name => IsOnPullRequest ? $"!{_screen.Id}" : $"{_screen.Id}";

    public string? Title => IsOnPullRequest ? _pullRequest!.Title : _workItem!.Shown?.Title;

    /// <summary>Who hears of it, and what it does besides.</summary>
    public string Notified => Edit is not null ? Edit.Consequence : IsOnPullRequest
        ? $"{WordText.Join(["The author", "the reviewers", .. Mentioned])} are notified. It counts as unresolved until someone resolves it."
        : $"{WordText.Join(["People who follow the work item", .. Mentioned])} are notified.";

    // Azure DevOps tells whoever is named as @<id> in what is sent, also in a text that was pasted.
    private List<string> Mentioned
    {
        get
        {
            var all = MarkdownMentions.FindPeople(Sent).Select(id => (Id: id, Mentions.FindPerson(id)?.Person.Name)).ToList();
            List<string> names = [.. all.Where(p => p.Name is { Length: > 0 }).Select(p =>
                all.Count(o => string.Equals(o.Name, p.Name, StringComparison.OrdinalIgnoreCase)) > 1 && _mentions.SignInName?.Invoke(p.Id) is { } signIn
                    ? $"{p.Name} ({signIn})"
                    : p.Name!)];
            return (all.Count - names.Count) switch
            {
                0 => names,
                1 => [.. names, "a person the app does not know"],
                var unknown => [.. names, $"{unknown} people the app does not know"],
            };
        }
    }

    /// <summary>The people and items that are known already, and those that were chosen: a preview reads nothing.</summary>
    public IMarkdownMentions Mentions { get; }

    /// <summary>The text as it stands in the box.</summary>
    public string Text => _mentions.Draft.Text;

    /// <summary>The text as it is sent, which is what the preview shows: a chosen person by their id. An image has its name until it has an address.</summary>
    public string Sent => _mentions.Draft.Encode();

    /// <summary>Where chosen people stand in <see cref="Text"/>, those that are sent as such.</summary>
    public IReadOnlyList<MentionRange> People => _mentions.Draft.Active;

    /// <summary>The list for the mark that is being typed.</summary>
    public MentionSuggestions Suggestions => _mentions.Suggestions;

    /// <summary>How many there are in the list, as a screen reader says it when it opens; null when it has none.</summary>
    public string? Offered => Suggestions.Rows is not [var first, ..] rows ? null : first switch
    {
        MentionPersonRow => WordText.Count(rows.Count, "person", "people"),
        MentionItemRow { Item.Kind: var kind } => WordText.Count(rows.Count, NameOf(kind)),
    };

    private static string NameOf(MentionKind kind) => kind switch
    {
        MentionKind.WorkItem => "work item",
        MentionKind.PullRequest => "pull request",
    };

    /// <summary>It is on its way.</summary>
    public bool IsSending { get; private set; }

    // Another one for each time it is sent.
    private object _write = new();

    /// <summary>What to say of it while it is on its way; else null.</summary>
    internal OnItsWay? OnItsWay => !IsSending ? null
        : Edit is { Words.Change: var change } ? new(_write, $"{change} is being saved.", $"It is not known whether y{change[1..]} was saved. The text is kept.")
        : new(_write, $"The comment on {Name} is being sent.", $"The comment on {Name} may have been sent. Look in the discussion before you send it again.");

    /// <summary>Why it was not sent the last time; null when it was not tried since the text was changed.</summary>
    public SendResult? NotSent { get; private set; }

    /// <summary>
    /// It was sent before and nobody knows whether it arrived: what to say of it, or null, as for a change, which is read again. It has <see cref="NotSent"/> in it when
    /// a later try did not go out. The words are true for every reason, which is not kept with the text.
    /// </summary>
    public string? MayHaveBeenSent =>
        Edit is not null || IsSending || _texts.Find(_item) is not { MayHaveBeenSent: true } ? null
        : NotSent is { } problem ? $"This try was not sent. {problem.Text} The one before may have been: look in the discussion before you send it again."
        : "The app did not hear whether Azure DevOps has it. Look in the discussion before you send it again.";

    /// <summary>
    /// It was not sent because what was stored before cannot be read, now or ever: only the person can say that it is given up
    /// (<see cref="GiveUpStoredAsync"/>).
    /// </summary>
    public bool CanGiveUpStored => NotSent is not null && _texts.IsUnreadable;

    /// <summary>Why nothing can be sent to the item now, or null.</summary>
    public string? Waits => IsOnPullRequest
        ? _pullRequest!.Shown is { } pr ? PullRequestRules.Closed(pr)?.Reason ?? (_screen.Field is not null && !_send.MayChangePullRequests() ? $"{WriteScopes.ChangePullRequests} is off in Settings." : WaitsForImages) : _pullRequest.Details.Trouble?.Text ?? "Reading the pull request"
        : _workItem!.OtherProject is { } project ? WorkItemRules.OtherProjectReason(project)
        : _workItem.Read.Value is null ? _workItem.Read.Trouble?.Text ?? "Reading the work item" : null;

    public bool CanSend => !IsSending && Waits is null && Images.Problem is null && (Edit?.CanSave ?? !string.IsNullOrWhiteSpace(Text));

    /// <summary>The next change of the text is an undo or a redo, until <see cref="EndUndo"/>.</summary>
    public void BeginUndo() => _mentions.Draft.ExpectUndoRedo();

    /// <summary>The undo has done what it does, maybe nothing.</summary>
    public void EndUndo() => _mentions.Draft.Settle(keepPaste: false);

    /// <summary>The text is this now, with the caret here: where it was changed is told by that.</summary>
    public void Write(string text, int? caret = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (IsSending || text == Text || Edit is { CanType: false })
        {
            return;
        }

        Images.Refusal = null;
        Change(() =>
        {
            Caret = Math.Clamp(caret ?? text.Length, 0, text.Length);
            _mentions.Draft.Update(text, caret);
            Suggestions.Update(caret ?? text.Length, typed: true);
        });
    }

    /// <summary>The caret is here now, and the text is the same.</summary>
    public void MoveTo(int caret)
    {
        Caret = Math.Clamp(caret, 0, Text.Length);
        Suggestions.Update(caret, typed: false);
    }

    /// <summary>The person chose a row: it is in the text now. Null when the list has it no more.</summary>
    /// <returns>Where the caret goes.</returns>
    public int? Choose(MentionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (IsSending || Edit is { CanType: false } || Suggestions.Accept(row) is not { } choice)
        {
            return null;
        }

        var caret = 0;
        Change(() => Caret = caret = _mentions.Put(choice).Caret);
        return caret;
    }

    private void Change(Action change)
    {
        _isChanging = true;
        change();
        FollowImages();
        _isChanging = false;

        // Of a text that is emptied nothing is left that may have been sent, though its images stay.
        KeepNow(Text.Length > 0 && _texts.Find(_item)?.MayHaveBeenSent == true);
        NotSent = null;
        RaiseChanged();
    }

    private void KeepNow(bool mayHaveBeenSent)
    {
        if (Edit is null)
        {
            _texts.Keep(_item, Now(mayHaveBeenSent));
        }
        else
        {
            Edit.Keep();
        }
    }

    // Both of one moment, and stored as one.
    private KeptText Now(bool mayHaveBeenSent) => new(Text, mayHaveBeenSent)
    {
        People = [.. _mentions.Draft.Ranges.Select(r => new KeptPerson(r.Start, r.Id, r.Name))],
        Images = Images.Kept,
    };

    private void FollowImages() => Images.Follow(Text);

    private void TakeKept()
    {
        var kept = _texts.Find(_item);
        if (kept is null ? Text.Length > 0 || Images.All.Count > 0 : !kept.Equals(Now(kept.MayHaveBeenSent)))
        {
            _mentions.Draft.Restore(kept?.Text ?? string.Empty, (kept?.People ?? []).Select(p => new MentionRange(p.At, p.Name.Length + 1, p.Id, p.Name)));
            Images.Take(kept?.Images ?? []);
            FollowImages();
            Caret = Text.Length;
            Suggestions.Close();
        }
    }

    private void OnLoaded()
    {
        if (Edit is null)
        {
            TakeKept();
        }
        else if (!IsSending)
        {
            var before = Text;
            Edit.TakeLate();
            BoxChanged(before);
        }

        RaiseChanged();
    }

    /// <summary>The person saw the comment in the discussion, or gives up their change of it: the text is not needed any more. Sends nothing.</summary>
    public void Remove()
    {
        if (IsSending)
        {
            return;
        }

        _texts.Keep(_item, null);
        if (Edit is null)
        {
            TakeKept();
        }
        else
        {
            // One that is being made ready is for the text that goes.
            CancelImages();
            var before = Text;
            Edit.TakeKept();
            if (Edit.CanType)
            {
                // The next opening reads the comment: an empty box is not its text.
                Edit.Forget();
            }

            BoxChanged(before);
        }

        NotSent = null;
        RaiseChanged();
        _ = Task.Run(_texts.Flush);
    }

    /// <summary>The person gives up the texts that are stored and cannot be read. This one stays.</summary>
    public async Task GiveUpStoredAsync()
    {
        await Task.Run(_texts.GiveUpStored);
        NotSent = null;
        RaiseChanged();
    }

    /// <summary>Reads the item when it is not there or old, and the images that are kept.</summary>
    public Task OpenAsync()
    {
        var item = IsOnPullRequest ? _pullRequest!.OpenAsync() : _workItem!.OpenAsync();
        return Task.WhenAll(item, Edit is null ? ReadKeptAsync() : OpenEditAsync(Edit, item));
    }

    private async Task ReadKeptAsync()
    {
        await _texts.LoadAsync();
        if (await Images.ReadAsync(_texts))
        {
            RaiseChanged();
        }
    }

    /// <summary>Reads the comments again: whether it is there is for the person to see.</summary>
    public Task ReadCommentsAsync() => IsOnPullRequest ? _pullRequest!.ReadCommentsAsync() : _workItem!.ReadCommentsAsync();

    /// <summary>The person tapped the button. A second tap does nothing.</summary>
    public async Task SendAsync()
    {
        if (!CanSend)
        {
            return;
        }

        Suggestions.Close();
        var wasUnsure = _texts.Find(_item)?.MayHaveBeenSent == true;

        // Now, while it is known: the pull request may be read again meanwhile.
        var repository = _pullRequest?.Shown?.RepositoryId;
        (IsSending, _write, NotSent, WasImageRefused) = (true, new object(), null, false);
        RaiseChanged();

        SendResult result;
        try
        {
            result = Edit is null
                ? await UploadImagesAsync(wasUnsure, repository) ?? await SendStoredAsync(repository)
                : await Edit.SaveAsync(() => UploadImagesAsync(wasUnsure, repository), NotStored);
        }
#pragma warning disable CA1031 // The send step tells whatever happens once it has begun: what comes here left before that.
        catch (Exception)
#pragma warning restore CA1031
        {
            result = new SendResult(SendOutcome.NotSent, "The app could not make it ready to send.");
        }
        finally
        {
            IsSending = false;
        }

        switch (result.Outcome)
        {
            case SendOutcome.Sent when Edit is not null:
                BoxChanged(string.Empty);
                break;
            case SendOutcome.Sent:
                _texts.Keep(_item, null);
                TakeKept();
                break;
            case SendOutcome.MayHaveBeenSent:
                break;
            case SendOutcome.ChangedMeanwhile when Edit is not null:
                break; // its stage says it
            case var _ when Edit is not null:
                NotSent = result;
                break;
            case SendOutcome.NotSent:
            case SendOutcome.ChangedMeanwhile:
            case SendOutcome.Rejected:
            case SendOutcome.Refused:
            case SendOutcome.TokenRefused:
                // Gone meanwhile: the phone was disconnected, and nothing is kept again. An earlier try may still be there.
                if (_texts.Find(_item) is { } kept)
                {
                    _texts.Keep(_item, kept with { MayHaveBeenSent = wasUnsure });
                }

                NotSent = result;
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }

        RaiseChanged();
        _ended(this, result);

        // Before anything is waited for: from now on an opening is a new one, which nothing here may end.
        var isAway = _isClosed || _wasLeft && !_isBack;
        var reopening = EndLeaveAsync();

        // Not a moment later: an app that is stopped now would say at its next start that this may have been sent.
        await Task.Run(_texts.Flush);

        // Not before: the item's screen may have come back already, and reads all of itself when it is outdated.
        if (_screen.Field is not null && result.Outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile)
        {
            _workItem?.OutdateTexts();
            if (result.Outcome != SendOutcome.Sent)
            {
                // The item's screen may be there already. That of a pull request does not know by itself that it is old.
                await (_pullRequest is not null ? _pullRequest.ReadCommentsAsync() : isAway ? _workItem!.ReadItemAgainAsync(withNames: true) : Task.CompletedTask);
            }
        }

        if (result.Outcome == SendOutcome.Sent)
        {
            // It is on the item's screen when Azure DevOps says so.
            await (_screen.Field is not null && _workItem is not null ? _workItem.ReadItemAgainAsync(withNames: true) : ReadCommentsAsync());
        }

        await reopening;
    }

    // First on the phone: when Android stops the app before the answer, the next start says that it may have been sent.
    // When that cannot be written, nothing is sent: that start would offer it as one that was not.
    private async Task<SendResult> SendStoredAsync(Guid? repository)
    {
        var text = Images.WithAddresses(Sent);
        _texts.Keep(_item, Now(mayHaveBeenSent: true));
        return await Task.Run(_texts.Flush) ? await SendOnceAsync(repository, text) ?? new SendResult(SendOutcome.NotSent, IsBusyWords) : NotStored();
    }

    private SendResult NotStored() =>
        new(SendOutcome.NotSent, _texts.IsUnreadable ? CannotRead : $"The phone could not store {Words.It}, and it does that before it sends one. Try again.");

    /// <summary>It is on no screen any more.</summary>
    internal void Close()
    {
        _isClosed = true;
        CancelImages();
        _texts.Loaded -= OnLoaded;
        Suggestions.Close();
        _held.Close();
        _workItem?.Changed -= RaiseChanged;
        _pullRequest?.Changed -= RaiseChanged;
    }

    internal const string IsBusyWords = "Another comment, or a change, is on its way. Try again when it is sent.";
    private const string CannotRead =
        "The phone stores a text before it sends it, and cannot read the ones it stored before. Try again. If that never helps, remove them: what you began on other items and did not send is lost, this text stays.";

    private Task<SendResult?> SendOnceAsync(Guid? repository, string text) => IsOnPullRequest
        ? _send.CommentOnPullRequestAsync(repository!.Value, _screen.Id, text)
        : _send.CommentOnWorkItemAsync(_screen.Id, text);

    private void RaiseChanged()
    {
        if (!_isChanging)
        {
            Changed?.Invoke();
        }
    }
}
