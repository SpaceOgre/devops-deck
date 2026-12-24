using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// A comment being written on a work item or a pull request. Its text is kept with every change (<see cref="KeptTexts"/>), so
/// closing the screen loses nothing. <see cref="SendAsync"/> is for a tap on the button and nothing else; a comment that is on
/// its way goes on when the screen is closed.
/// </summary>
public sealed class CommentPage
{
    private readonly CommentScreen _screen;
    private readonly WorkItemPage? _workItem;
    private readonly PullRequestPage? _pullRequest;
    private readonly KeptTexts _texts;
    private readonly KeptFor _item;
    private readonly SendStep _send;
    private readonly Action<CommentPage, SendResult> _ended;

    internal CommentPage(CommentScreen screen, WorkItemPage? workItem, PullRequestPage? pullRequest, KeptTexts texts, KeptFor item, SendStep send, Action<CommentPage, SendResult> ended)
    {
        (_screen, _workItem, _pullRequest, _texts, _item, _send, _ended) = (screen, workItem, pullRequest, texts, item, send, ended);
        _texts.Loaded += RaiseChanged;
        _workItem?.Changed += RaiseChanged;
        _pullRequest?.Changed += RaiseChanged;
    }

    public event Action? Changed;

    public CommentScreen Screen => _screen;

    public bool IsOnPullRequest => _pullRequest is not null;

    /// <summary><c>4101</c> or <c>!4821</c>.</summary>
    public string Name => IsOnPullRequest ? $"!{_screen.Id}" : $"{_screen.Id}";

    public string? Title => IsOnPullRequest ? _pullRequest!.Title : _workItem!.Shown?.Title;

    /// <summary>Who hears of it, and what it does besides.</summary>
    public string Notified => IsOnPullRequest
        ? $"The author and the reviewers are notified{AndMentioned}. It counts as unresolved until someone resolves it."
        : $"People who follow the work item are notified{AndMentioned}.";

    // Azure DevOps tells whoever is named as @<id>, also in a text that was pasted.
    private string AndMentioned => MarkdownMentions.FindPeople(Text).Count switch
    {
        0 => string.Empty,
        1 => ", and the person it mentions",
        var people => $", and the {people} people it mentions",
    };

    /// <summary>The people and items that are known already: a preview reads nothing.</summary>
    public IMarkdownMentions Mentions => IsOnPullRequest ? _pullRequest!.Mentions : _workItem!.Mentions;

    public string Text => _texts.Find(_item)?.Text ?? string.Empty;

    /// <summary>It is on its way.</summary>
    public bool IsSending { get; private set; }

    /// <summary>Why it was not sent the last time; null when it was not tried since the text was changed.</summary>
    public SendResult? NotSent { get; private set; }

    /// <summary>
    /// It was sent before and nobody knows whether it arrived: what to say of it, or null. It has <see cref="NotSent"/> in it when
    /// a later try did not go out. The words are true for every reason, which is not kept with the text.
    /// </summary>
    public string? MayHaveBeenSent =>
        IsSending || _texts.Find(_item) is not { MayHaveBeenSent: true } ? null
        : NotSent is { } problem ? $"This try was not sent. {problem.Text} The one before may have been: look in the discussion before you send it again."
        : "The app did not hear whether Azure DevOps has it. Look in the discussion before you send it again.";

    /// <summary>
    /// It was not sent because what was stored before cannot be read, now or ever: only the person can say that it is given up
    /// (<see cref="GiveUpStoredAsync"/>).
    /// </summary>
    public bool CanGiveUpStored => NotSent is not null && _texts.IsUnreadable;

    /// <summary>Why nothing can be sent to the item now, or null.</summary>
    public string? Waits => IsOnPullRequest
        ? _pullRequest!.Shown is { } pr ? PullRequestRules.Closed(pr)?.Reason : _pullRequest.Details.Trouble?.Text ?? "Reading the pull request"
        : _workItem!.OtherProject is { } project ? WorkItemRules.OtherProjectReason(project)
        : _workItem.Read.Value is null ? _workItem.Read.Trouble?.Text ?? "Reading the work item" : null;

    public bool CanSend => !IsSending && Waits is null && !string.IsNullOrWhiteSpace(Text);

    /// <summary>The text is this now.</summary>
    public void Write(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (IsSending || text == Text)
        {
            return;
        }

        _texts.Keep(_item, new KeptText(text, _texts.Find(_item)?.MayHaveBeenSent == true));
        NotSent = null;
        RaiseChanged();
    }

    /// <summary>The person saw the comment in the discussion: the text is not needed any more. Sends nothing.</summary>
    public void Remove()
    {
        if (IsSending)
        {
            return;
        }

        _texts.Keep(_item, null);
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

    /// <summary>Reads the item when it is not there or old.</summary>
    public Task OpenAsync() => Task.WhenAll(_texts.LoadAsync(), IsOnPullRequest ? _pullRequest!.OpenAsync() : _workItem!.OpenAsync());

    /// <summary>Reads the comments again: whether it is there is for the person to see.</summary>
    public Task ReadCommentsAsync() => IsOnPullRequest ? _pullRequest!.ReadCommentsAsync() : _workItem!.ReadCommentsAsync();

    /// <summary>The person tapped the button. A second tap does nothing.</summary>
    public async Task SendAsync()
    {
        if (!CanSend)
        {
            return;
        }

        var text = Text;
        var wasUnsure = _texts.Find(_item)!.MayHaveBeenSent;

        // Now, while it is known: the pull request may be read again meanwhile.
        var repository = _pullRequest?.Shown?.RepositoryId;
        (IsSending, NotSent) = (true, null);
        RaiseChanged();

        // First on the phone: when Android stops the app before the answer, the next start says that it may have been sent.
        // When that cannot be written, nothing is sent: that start would offer it as one that was not.
        _texts.Keep(_item, new KeptText(text, MayHaveBeenSent: true));
        SendResult result;
        try
        {
            result = await Task.Run(_texts.Flush)
                ? await SendOnceAsync(repository, text) ?? new SendResult(SendOutcome.NotSent, "Another comment, or a change, is on its way. Try again when it is sent.")
                : new SendResult(SendOutcome.NotSent, _texts.IsUnreadable ? CannotRead : "The phone could not store the comment, and it does that before it sends one. Try again.");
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
            case SendOutcome.Sent:
                _texts.Keep(_item, null);
                break;
            case SendOutcome.MayHaveBeenSent:
                break;
            default:
                // Gone meanwhile: the phone was disconnected, and nothing is kept again. An earlier try may still be there.
                if (_texts.Find(_item) is { } kept)
                {
                    _texts.Keep(_item, kept with { MayHaveBeenSent = wasUnsure });
                }

                NotSent = result;
                break;
        }

        RaiseChanged();
        _ended(this, result);

        // Not a moment later: an app that is stopped now would say at its next start that this may have been sent.
        await Task.Run(_texts.Flush);
        if (result.Outcome == SendOutcome.Sent)
        {
            // It is in the list when Azure DevOps says so.
            await ReadCommentsAsync();
        }
    }

    /// <summary>It is on no screen any more.</summary>
    internal void Close()
    {
        _texts.Loaded -= RaiseChanged;
        _workItem?.Changed -= RaiseChanged;
        _pullRequest?.Changed -= RaiseChanged;
    }

    private const string CannotRead =
        "The phone stores a comment before it sends it, and cannot read the ones it stored before. Try again. If that never helps, remove them: what you began on other items and did not send is lost, this text stays.";

    private Task<SendResult?> SendOnceAsync(Guid? repository, string text) => IsOnPullRequest
        ? _send.CommentOnPullRequestAsync(repository!.Value, _screen.Id, text)
        : _send.CommentOnWorkItemAsync(_screen.Id, text);

    private void RaiseChanged() => Changed?.Invoke();
}
