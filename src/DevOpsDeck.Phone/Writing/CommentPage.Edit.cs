namespace DevOpsDeck.Phone.Writing;

/// <summary>Changing an own comment, a long text of a work item or the description of a pull request, instead of writing a new comment: what of it is on this screen. The rest is <see cref="CommentEdit"/>'s.</summary>
public sealed partial class CommentPage
{
    // Its screen was closed while it was on its way.
    private bool _wasLeft;

    // And opened again before that ended.
    private bool _isBack;

    // The change by somebody else that is looked at.
    private EditOvertaken? _looksAt;

    /// <summary>The change of a text that is there; null for a new comment.</summary>
    public CommentEdit? Edit { get; }

    /// <summary>The text there now is on the screen, in place of the box: until the person goes back or decides, or it is another one.</summary>
    public bool LooksAtTheirs => _looksAt is not null && Edit is { Stage: EditOvertaken now } && ReferenceEquals(now, _looksAt);

    /// <summary>Shows the text there now, or the box again.</summary>
    public void LookAtTheirs(bool looks)
    {
        _looksAt = looks && Edit is { Stage: EditOvertaken now } ? now : null;
        RaiseChanged();
    }

    /// <summary>The comment has another text now: it goes into the box, and what was typed is kept. Sends nothing.</summary>
    public void UseTheirs() => Decide(e => e.UseTheirs());

    /// <summary>What was typed may take the place of the text there now. Sends nothing.</summary>
    public void KeepMine() => Decide(e => e.KeepMine());

    /// <summary>What was typed before another text came into the box is there again. Sends nothing.</summary>
    public void BringBack() => Decide(e => e.BringBack());

    private void Decide(Action<CommentEdit> decide)
    {
        if (IsSending || Edit is null)
        {
            return;
        }

        var before = Text;
        decide(Edit);
        NotSent = null;
        BoxChanged(before);
        RaiseChanged();
    }

    // The page put another text into the box.
    private void BoxChanged(string before)
    {
        FollowImages();
        if (Text != before)
        {
            Caret = Text.Length;
            Suggestions.Close();
        }
    }

    /// <summary>It is on no screen any more, and stays until what it does has ended.</summary>
    internal void Leave()
    {
        (_isBack, _looksAt) = (false, null);
        if (Edit is { Stage: EditBeingRead })
        {
            // An image that waits for the text would wait for a read that nobody asks for.
            CancelImages();
        }

        if (IsBusy)
        {
            _wasLeft = true;
        }
        else
        {
            Edit?.Forget();
        }
    }

    /// <summary>Reads the comment again after a failure.</summary>
    public Task ReadEditAsync() => OpenEditAsync(Edit!, Task.CompletedTask);

    private async Task OpenEditAsync(CommentEdit edit, Task item)
    {
        if (IsSending || _wasLeft)
        {
            _isBack = _wasLeft;
            return;
        }

        await _texts.LoadAsync();

        // The address of a comment on a pull request names its repository, which a list may have said already.
        if (_pullRequest is { Shown: null })
        {
            await item;
        }

        var before = Text;
        var opening = edit.OpenAsync(() => item, () => !_isClosed, () => BoxChanged(before));
        RaiseChanged();
        if (await opening)
        {
            RaiseChanged();
            await ReadKeptAsync();
        }
    }

    // What was decided counts while the screen is open: it was closed meanwhile.
    private Task EndLeaveAsync()
    {
        var (wasLeft, isBack) = (_wasLeft, _isBack);
        (_wasLeft, _isBack) = (false, false);
        if (!wasLeft || Edit is not { } edit)
        {
            return Task.CompletedTask;
        }

        edit.Forget();
        return isBack && !_isClosed ? OpenEditAsync(edit, Task.CompletedTask) : Task.CompletedTask;
    }
}
