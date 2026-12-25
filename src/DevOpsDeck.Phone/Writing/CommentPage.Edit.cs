namespace DevOpsDeck.Phone.Writing;

/// <summary>Changing an own comment instead of writing a new one: what of it is on this screen. The rest is <see cref="CommentEdit"/>'s.</summary>
public sealed partial class CommentPage
{
    // Its screen was closed while it was on its way.
    private bool _wasLeft;

    // And opened again before that ended.
    private bool _isBack;

    /// <summary>The change of a comment; null for a new one.</summary>
    public CommentEdit? Edit { get; }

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
        if (IsSending)
        {
            (_wasLeft, _isBack) = (true, false);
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
        if (IsSending)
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
        var opening = edit.OpenAsync(() => item, () => !_isClosed);
        RaiseChanged();
        if (await opening)
        {
            BoxChanged(before);
            RaiseChanged();
            await ReadKeptAsync();
        }
    }

    // What was decided counts while the screen is open: it was closed meanwhile.
    private async Task EndLeaveAsync()
    {
        if (_wasLeft && Edit is { } edit)
        {
            var isBack = _isBack;
            (_wasLeft, _isBack) = (false, false);
            edit.Forget();
            if (isBack)
            {
                await OpenEditAsync(edit, Task.CompletedTask);
            }
        }
    }
}
