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
    private string? _unsure;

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
        ? "The author and the reviewers are notified. It counts as unresolved until someone resolves it."
        : "People who follow the work item are notified.";

    /// <summary>The people and items that are known already: a preview reads nothing.</summary>
    public IMarkdownMentions Mentions => IsOnPullRequest ? _pullRequest!.Mentions : _workItem!.Mentions;

    public string Text => _texts.Find(_item)?.Text ?? string.Empty;

    /// <summary>It is on its way.</summary>
    public bool IsSending { get; private set; }

    /// <summary>Why it was not sent the last time; null when it was not tried since the text was changed.</summary>
    public SendResult? NotSent { get; private set; }

    /// <summary>It was sent before without an answer: why that is not known, or null.</summary>
    public string? MayHaveBeenSent =>
        IsSending || _texts.Find(_item) is not { MayHaveBeenSent: true } ? null : $"{_unsure ?? "The connection broke before Azure DevOps answered."} Look in the discussion before you send it again.";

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
        (IsSending, NotSent) = (true, null);
        RaiseChanged();

        // First on the phone: when Android stops the app before the answer, the next start says that it may have been sent.
        _texts.Keep(_item, new KeptText(text, MayHaveBeenSent: true));
        // When that cannot be written, nothing is sent: that start would offer it as one that was not.
        SendResult result;
        try
        {
            result = await Task.Run(_texts.Flush)
                ? await SendOnceAsync(text) ?? new SendResult(SendOutcome.NotSent, "Another comment is on its way. Try again when it is sent.")
                : new SendResult(SendOutcome.NotSent, "The phone could not store the comment, and it does that before it sends one. Try again.");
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
                _unsure = result.Text;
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

    private Task<SendResult?> SendOnceAsync(string text) => IsOnPullRequest
        ? _send.CommentOnPullRequestAsync(_pullRequest!.Shown!.RepositoryId, _screen.Id, text)
        : _send.CommentOnWorkItemAsync(_screen.Id, text);

    private void RaiseChanged() => Changed?.Invoke();
}
