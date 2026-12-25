using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// The dialog of <see cref="ActionPipeline"/> while its message changes a text that is in Azure DevOps (<see cref="ActionComment.Edit"/>).
/// Whatever goes wrong, the same dialog opens again with what was typed; when it is closed then, or cannot open again (another
/// connection), the text is kept in memory until the app closes, and the next edit of the same text begins with it.
/// </summary>
public sealed partial class DialogEdit : ObservableObject
{
    private sealed record Kept(DraftText Typed, string Sent, string Began, IReadOnlyList<TextImageRow> Images);

    private readonly ActionPipeline _pipeline;
    private readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private MessageEdit? _edit;
    private TextMentions? _mentions;
    private (DraftText Typed, string Sent)? _typed;
    private string? _listed;
    private bool _wentWrong;

    internal DialogEdit(ActionPipeline pipeline)
    {
        _pipeline = pipeline;
        _pipeline.Imaging.PropertyChanged += (_, _) => Changed();
        _pipeline.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActionPipeline.Comment))
            {
                Changed();
            }
            else if (e.PropertyName == nameof(ActionPipeline.Pending) && _edit is not null)
            {
                if (_pipeline.Pending is null)
                {
                    _typed = (_pipeline.Drafting.Typed(), _pipeline.SentComment); // its people are forgotten next
                }

                OnEditChanged(null, e); // the text was there before the dialog was open
            }
        };
    }

    /// <summary>Whether the dialog shown changes a text.</summary>
    public bool IsOpen => _edit is not null && _pipeline.IsConfirming;

    /// <summary>Why it cannot be saved now, or null.</summary>
    public string? Problem => IsOpen ? _edit!.Problem(Sent) : null;

    /// <summary>In the dialog's foot: the images it uploads, and how long the text is or what saving does.</summary>
    public string? FootNote => (_pipeline.Imaging.Images?.CountText, IsOpen ? _edit!.FootNote(Sent) : null) switch
    {
        ({ } images, { } note) => $"{images} · {note}",
        var (images, note) => images ?? note,
    };

    /// <summary>The people the edit newly mentions, or null; those the text named before are not said again.</summary>
    public string? MentionsText => !IsOpen || _mentions is null || !Sent.Contains("@<", StringComparison.Ordinal) ? null
        : _mentions.NewPeople(_edit!.Began, Sent) switch
        {
            null => "Whom it names could not be read.",
            [] => null,
            var people => $"Newly mentions {Lists.WordText.Join(people)}, who may be notified.",
        };

    public EditNotice? Notice => _edit?.Notice;

    public EditConflict? Conflict => _edit?.Conflict;

    /// <summary>The text there now, with the people it mentions by name.</summary>
    public string? TheirText => _edit is { Conflict: { } conflict } edit
        ? _mentions?.InNames(edit.Began, conflict.Theirs)(conflict.Theirs) ?? conflict.Theirs : null;

    /// <summary>The read of a text for an edit, until its dialog is open; screenshots and tests wait for it.</summary>
    public Task Reading { get; private set; } = Task.CompletedTask;

    /// <summary>The read after a list showed another text than the open edit began with, or null.</summary>
    internal Task? Looking { get; private set; }

    // As it is sent, with the addresses its images have so far.
    private string Sent => _pipeline.Imaging.Images?.WithAddresses(_pipeline.SentComment) ?? _pipeline.SentComment;

    // ---- Opening ----

    /// <summary>
    /// Reads the whole text and gives the request to open; null when it cannot be edited, which is said in the notice, or when
    /// the person went on to something else meanwhile.
    /// </summary>
    /// <param name="what">What is read, for the notice: <c>your comment</c>.</param>
    /// <param name="read">Reads it.</param>
    /// <param name="create">The request for the text as read.</param>
    /// <param name="isShown">Whether what it belongs to is still shown.</param>
    public async Task<ActionRequest?> OpenAsync(string what, Func<CancellationToken, Task<TextRead>> read, Func<string, ActionRequest> create, Func<bool> isShown)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(isShown);
        if (_pipeline.IsBusy)
        {
            _pipeline.ReportBusy();
            return null;
        }

        if (!Reading.IsCompleted)
        {
            return null; // pressed twice
        }

        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Reading = ended.Task;
        var (era, doing) = (_pipeline.Era, $"Reading {what}…");
        _pipeline.Pages.Doing = doing;
        try
        {
            var now = await read(CancellationToken.None);
            return era != _pipeline.Era || !isShown() ? null : now switch
            {
                TextFound found => create(found.Text),
                TextGone gone => Refuse(gone.Reason),
                TextLocked locked => Refuse(locked.Reason),
                TextNotRead unread => Refuse($"Could not read {what}. {unread.Reason}"),
            };
        }
        finally
        {
            if (_pipeline.Pages.Doing == doing)
            {
                _pipeline.Pages.Doing = null;
            }

            ended.SetResult();
        }

        ActionRequest? Refuse(string reason)
        {
            _pipeline.ReportFailure(reason);
            return null;
        }
    }

    /// <summary>A dialog opens: the session its mentions are typed in when it changes a text, else null.</summary>
    internal MentionSession? Open(ActionComment? comment)
    {
        if (comment?.Edit != _edit)
        {
            _edit?.PropertyChanged -= OnEditChanged;
            _edit = comment?.Edit;
            _edit?.PropertyChanged += OnEditChanged;
            (_mentions, _typed, _listed, _wentWrong, Looking) = (null, null, null, false, null);
        }

        _mentions = _edit is null ? null : new TextMentions(new TextWriting(comment!.Mentions, comment.PreviewMentions, _mentions?.Chosen));
        return _mentions?.Session;
    }

    /// <summary>What the dialog starts with when it did not come back: what was kept of an earlier one, else the text there. Null when it changes none.</summary>
    internal DraftText? Begin()
    {
        if (_edit is not { } edit || _mentions is not { } mentions)
        {
            return null;
        }

        if (_kept.TryGetValue(edit.Key, out var kept) && edit.IsChanged(kept.Sent))
        {
            _wentWrong = true;
            edit.Resume(kept.Began);
            _pipeline.Imaging.Images?.Take(kept.Images);
            return kept.Typed;
        }

        _kept.Remove(edit.Key); // it was saved after all
        var shown = mentions.Show(edit.Began);
        return new(shown, [.. mentions.Session.Draft.Ranges.Select(r => new DraftMention(r.Start, r.Id, r.Name))]);
    }

    // ---- Somebody else's change ----

    /// <summary>
    /// A list was read again and shows <paramref name="text"/> for the text under <paramref name="key"/> (null: no such text any more).
    /// When the open edit began with another one, its own read says what is so; the list may be older or cut.
    /// </summary>
    /// <param name="key">Which text.</param>
    /// <param name="text">What the list says.</param>
    /// <param name="isCut">The list gives only its beginning.</param>
    public void Listed(string key, string? text, bool isCut = false)
    {
        if (!IsOpen || _edit is not { } edit || edit.Key != key || text == edit.Began
            || (isCut && text is not null && edit.Began.StartsWith(text, StringComparison.Ordinal)) || (Looking is not null && text == _listed))
        {
            return;
        }

        _listed = text;
        Looking = edit.LookAsync(() => IsOpen && ReferenceEquals(edit, _edit));
    }

    /// <summary>The key of the text the open dialog changes, or null.</summary>
    public string? OpenKey => IsOpen ? _edit!.Key : null;

    /// <summary>The text there takes the place of what is typed.</summary>
    [RelayCommand]
    public void UseTheirs()
    {
        if (IsOpen && _edit is { Conflict: { } conflict } edit && _mentions is { } mentions)
        {
            edit.TakeTheirs();
            _pipeline.Comment = mentions.Show(conflict.Theirs);
        }
    }

    /// <summary>What is typed goes on from the text there. Nothing is sent: that is Save's, which compares again.</summary>
    [RelayCommand]
    public void PutMineOnTheirs()
    {
        if (IsOpen)
        {
            _edit!.TakeTheirs();
        }
    }

    // ---- Sending ----

    /// <summary>Sends <paramref name="action"/>; an edit comes back with its text whenever it did not go through.</summary>
    internal async Task SendAsync(ActionRequest action, string text, CancellationToken cancellationToken)
    {
        if (_edit is not { } edit || action.Comment?.Edit != edit)
        {
            await _pipeline.Imaging.SendAsync(action, text, cancellationToken);
            return;
        }

        var era = _pipeline.Era;
        bool GoesOn() => era == _pipeline.Era && RemovedProject.Of(action) is null;
        edit.GoesOn = GoesOn;
        _wentWrong = true;
        var images = _pipeline.Imaging.Images;
        try
        {
            if (images is { ToUpload.Count: > 0 })
            {
                await edit.EnsureUnchangedAsync(cancellationToken); // no image is uploaded for a text that cannot be saved
            }

            await _pipeline.Imaging.SendAsync(action, text, cancellationToken);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && GoesOn())
        {
            if (images?.Failure is null)
            {
                var there = images?.Rows.Count(r => r is { IsInText: true, Address: not null }) ?? 0;
                edit.Say(there == 0 ? null : TextImages.AlreadyThere(there));
            }

            _pipeline.Imaging.ComeBack();
            throw;
        }
    }

    /// <summary>The dialog is closed for good.</summary>
    internal void Ended(ActionOutcome outcome, TextImages images)
    {
        if (_edit is not { } edit)
        {
            return;
        }

        var typed = _typed;
        var isLost = (_wentWrong || edit.Conflict is not null) && outcome != ActionOutcome.Sent && edit.Closed is null;
        Open(null);
        if (!isLost || typed is not var (text, sent) || string.IsNullOrWhiteSpace(sent) || !edit.IsChanged(sent))
        {
            _kept.Remove(edit.Key);
            return;
        }

        // Images are large: only the last text kept has its own.
        foreach (var (key, other) in _kept.Where(k => k.Value.Images.Count > 0).ToList())
        {
            _kept[key] = other with { Images = [] };
        }

        _kept[edit.Key] = new(text, sent, edit.Began, [.. images.Rows]);
        const string Words = "Your text is kept until the app closes: Edit opens it again.";
        if (outcome == ActionOutcome.Cancelled)
        {
            _pipeline.ReportSuccess($"It is not saved. {Words}", new ActionFollowUp("Discard", () =>
            {
                _kept.Remove(edit.Key);
                _pipeline.ReportSuccess("Discarded.");
            }));
        }
        else
        {
            _pipeline.ReportFailure($"{_pipeline.LastResult?.Message} {Words}".TrimStart());
        }
    }

    /// <summary>The text, its images or what is known of the text there changed.</summary>
    internal void Changed() => OnPropertyChanged(string.Empty);

    private void OnEditChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        Changed();
        _pipeline.WarningChanged();
    }
}
