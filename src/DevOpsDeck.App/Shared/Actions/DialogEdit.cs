using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>One text whose Edit was pressed.</summary>
/// <param name="Key">Which text it is (<see cref="MessageEdit.Key"/>).</param>
/// <param name="What">What is read, for the notice: <c>your comment</c>.</param>
/// <param name="Connection">Where it is.</param>
/// <param name="Read">Reads the whole text.</param>
/// <param name="Create">The request for the text as read.</param>
/// <param name="IsShown">Whether what it belongs to is still shown.</param>
public sealed record EditOpening(
    string Key, string What, ActiveConnection Connection, Func<CancellationToken, Task<TextRead>> Read, Func<string, ActionRequest> Create, Func<bool> IsShown);

/// <summary>
/// The dialog of <see cref="ActionPipeline"/> while its message changes a text that is in Azure DevOps (<see cref="ActionComment.Edit"/>).
/// Whatever goes wrong, the same dialog opens again with what was typed. A changed text whose dialog is closed, or cannot open
/// again (another connection), is kept in memory until the app closes, with its images, and the next edit of it begins with it.
/// </summary>
public sealed partial class DialogEdit : ObservableObject
{
    private sealed record Kept(DraftText Typed, string Sent, string Began, IReadOnlyList<TextImageRow> Images);

    private readonly ActionPipeline _pipeline;
    private readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private MessageEdit? _edit;
    private TextMentions? _mentions;
    private (DraftText Typed, string Sent)? _typed;
    private ListedText? _listed;
    private EditConflict? _shownConflict;
    private (EditOpening Of, object? Place, CancellationTokenSource Stop)? _reading;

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
    public string? Problem => IsOpen ? _edit!.Problem(WithRoom) ?? NotAmongImages : null;

    // An image of another text, or one whose row is gone: its line would be sent as a picture that is nowhere.
    private string? NotAmongImages => _pipeline.Imaging.Images?.MissingNames.Where(n => !_edit!.ImagesThere.Contains(n)).ToList() is { Count: > 0 } names
        ? $"{Lists.WordText.Join(names)} {(names.Count == 1 ? "is" : "are")} not among the images: add {(names.Count == 1 ? "it" : "them")} again, or take the line out." : null;

    /// <summary>In the dialog's foot: the images it uploads, and how long the text is or what saving does.</summary>
    public string? FootNote => (_pipeline.Imaging.Images?.CountText, IsOpen ? _edit!.FootNote(WithRoom) : null) switch
    {
        ({ } images, { } note) => $"{images} · {note}",
        var (images, note) => images ?? note,
    };

    /// <summary>The people the edit newly mentions, or null; those the text named before are not said again.</summary>
    public string? MentionsText => !IsOpen || _mentions is null || !Sent.Contains("@<", StringComparison.Ordinal) ? null
        : _mentions.NewPeople(_edit!.Began, Sent) switch
        {
            NamesNotRead => "Whom it names could not be read.",
            NewNames { Names: [] } => null,
            NewNames { Names: var people } => $"Newly mentions {Lists.WordText.Join(people)}, who may be notified.",
        };

    /// <summary>What to say beside the text, or null.</summary>
    public EditNotice? Notice => _edit?.State switch
    {
        EditNotice notice => notice,
        EditClosed closed => closed.Notice,
        _ => null,
    };

    /// <summary>Somebody's change that came first, until the person decides about it.</summary>
    public EditConflict? Conflict => _edit is { State: EditConflict conflict } ? conflict : null;

    /// <summary>The text there now, with the people it mentions by name.</summary>
    public string? TheirText => Conflict is { } conflict
        ? _mentions?.InNames(_edit!.Began, conflict.Theirs)(conflict.Theirs) ?? conflict.Theirs : null;

    /// <summary>The names of people only their text mentions are read, or null.</summary>
    internal Task? Naming { get; private set; }

    /// <summary>Asks the view to put the keyboard focus in the box: the button that had it is gone.</summary>
    public event EventHandler? BoxAsked;

    /// <summary>Puts a text on the clipboard; the shell sets it.</summary>
    public Func<string, Task<bool>>? Copy { get; set; }

    // What the person looks at, to compare, and whether they have begun something that is not this pipeline's.
    private Func<object?>? Place { get; set; }

    private Func<bool>? IsTaken { get; set; }

    /// <summary>The shell says where the person is, so that no dialog opens over something else.</summary>
    /// <param name="place">What they look at (the page, the tab beside), to compare.</param>
    /// <param name="isTaken">Whether the palette or a dialog of another kind is open.</param>
    public void Watch(Func<object?> place, Func<bool> isTaken) => (Place, IsTaken) = (place, isTaken);

    /// <summary>The read of a text for an edit, until its dialog is open; screenshots and tests wait for it.</summary>
    public Task Reading { get; private set; } = Task.CompletedTask;

    /// <summary>The read after a list showed another text than the open edit began with, or null.</summary>
    internal Task? Looking { get; private set; }

    // As it is sent, with the addresses its images have so far.
    private string Sent => _pipeline.Imaging.Images?.WithAddresses(_pipeline.SentComment) ?? _pipeline.SentComment;

    // The same as long as it will be, for the limit.
    private string WithRoom => _pipeline.Imaging.Images?.WithRoom(_pipeline.SentComment) ?? _pipeline.SentComment;

    // ---- Opening ----

    /// <summary>
    /// Edit was pressed: false when another action is open, <paramref name="check"/> says no, or another text is still being read,
    /// which is said in the notice. Else the text is read, and its dialog opens.
    /// </summary>
    /// <param name="check">Whether it can be edited.</param>
    /// <param name="opening">The text.</param>
    /// <param name="starting">Told when it starts.</param>
    public bool Start(ActionAvailability check, EditOpening opening, Action? starting = null)
    {
        ArgumentNullException.ThrowIfNull(opening);
        if (_pipeline.IsBusy)
        {
            _pipeline.ReportBusy();
            return false;
        }

        if (!check.CanRun)
        {
            _pipeline.ReportFailure(check.Reason ?? "It cannot be edited here.");
            return false;
        }

        if (IsReadingAnother(opening))
        {
            return false;
        }

        starting?.Invoke();
        _ = RunAsync();
        return true;

        async Task RunAsync()
        {
            if (await OpenAsync(opening) is { } request)
            {
                await _pipeline.RunAsync(request.On(opening.Connection));
            }
        }
    }

    // Says so when a read the person still waits for is on its way; one they left ends.
    private bool IsReadingAnother(EditOpening opening)
    {
        if (_reading is not { } reading)
        {
            return false;
        }

        if (!IsStillThere(reading.Of, reading.Place))
        {
            reading.Stop.Cancel();
            _reading = null;
            return false;
        }

        if (reading.Of.Key != opening.Key)
        {
            _pipeline.ReportFailure($"Still reading {reading.Of.What}: its box opens in a moment.");
        }

        return true;
    }

    private bool IsStillThere(EditOpening opening, object? place) => opening.IsShown() && Equals(place, Place?.Invoke());

    /// <summary>
    /// Reads the whole text and gives the request to open; null when it cannot be edited, which is said in the notice, or when
    /// the person went on to something else meanwhile: its dialog never opens over that.
    /// </summary>
    public async Task<ActionRequest?> OpenAsync(EditOpening opening)
    {
        ArgumentNullException.ThrowIfNull(opening);
        if (_pipeline.IsBusy)
        {
            _pipeline.ReportBusy();
            return null;
        }

        if (IsReadingAnother(opening))
        {
            return null;
        }

        using var stop = new CancellationTokenSource();
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Reading = ended.Task;
        var (era, place, doing) = (_pipeline.Era, Place?.Invoke(), $"Reading {opening.What}…");
        _reading = (opening, place, stop);
        _pipeline.Pages.Doing = doing;
        try
        {
            var now = await opening.Read(stop.Token);
            return stop.IsCancellationRequested || era != _pipeline.Era || _pipeline.IsBusy || IsTaken?.Invoke() == true || !IsStillThere(opening, place) ? null : now switch
            {
                TextFound found => opening.Create(found.Text),
                TextGone gone => Refuse(gone.Reason),
                TextLocked locked => Refuse(locked.Reason),
                TextNotRead unread => Refuse($"Could not read {opening.What}. {unread.Reason}"),
            };
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            // Not when another read took its place.
            if (_reading?.Stop == stop)
            {
                _reading = null;
                _pipeline.Pages.Doing = _pipeline.Pages.Doing == doing ? null : _pipeline.Pages.Doing;
            }

            ended.SetResult();
        }

        ActionRequest? Refuse(string reason)
        {
            var kept = _kept.GetValueOrDefault(opening.Key);
            _pipeline.ReportFailure(kept is null ? reason : $"{reason} What you typed before is kept until the app closes.", kept is null ? null : CopyOf(kept.Typed.Text));
            return null;
        }
    }

    // "Copy" in a notice: the only way left to a text that cannot be opened again.
    private ActionFollowUp? CopyOf(string text) => Copy is not { } copy ? null
        : new("Copy", () => _ = _pipeline.RunAsync(ActionRequest.Copy("your text", text, "Copied your text.", copy)));

    /// <summary>A dialog opens: the session its mentions are typed in when it changes a text, else null.</summary>
    internal MentionSession? Open(ActionComment? comment)
    {
        if (comment?.Edit != _edit)
        {
            _edit?.PropertyChanged -= OnEditChanged;
            _edit = comment?.Edit;
            _edit?.PropertyChanged += OnEditChanged;
            (_mentions, _typed, _listed, _shownConflict, Looking, Naming) = (null, null, null, null, null, null);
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
    /// A list was read again and says <paramref name="listed"/> of the text under <paramref name="key"/>. When the open edit began with
    /// another one, its own read says what is so; the list may be older.
    /// </summary>
    public void Listed(string key, ListedText listed)
    {
        if (!IsOpen || _edit is not { } edit || edit.Key != key || (Looking is not null && Equals(listed, _listed)))
        {
            return;
        }

        var isKnown = listed switch
        {
            TextFound found => TextLines.AreSame(found.Text, edit.Began),
            TextBeginning beginning => edit.Began.StartsWith(beginning.Text, StringComparison.Ordinal),
            TextNotListed => false,
        };
        if (isKnown)
        {
            return;
        }

        _listed = listed;
        Looking = edit.LookAsync(() => IsOpen && ReferenceEquals(edit, _edit));
    }

    /// <summary>The key of the text the open dialog changes, or null.</summary>
    public string? OpenKey => IsOpen ? _edit!.Key : null;

    /// <summary>The text there takes the place of what is typed, as typing would: Undo brings that back.</summary>
    [RelayCommand]
    public void UseTheirs()
    {
        if (!IsOpen || Conflict is not { } conflict || _mentions is not { } mentions)
        {
            return;
        }

        _pipeline.IsPreviewing = false;
        _edit!.TakeTheirs(isInBox: true);

        // With one kind of line ending, as the box writes them; those there are put back when it is sent.
        mentions.Replace(TextLines.Unified(conflict.Theirs), shown =>
        {
            if (_pipeline.Imaging.Images?.Box is { } box)
            {
                box.Replace(0, box.Now.Text.Length, shown);
            }

            _pipeline.Comment = shown; // the same already, unless no box is shown
        });
        mentions.Session.Suggestions.Dismiss(); // nobody typed what it ends with
        BoxAsked?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What is typed goes on and is to replace the text there. Nothing is sent: that is Save's, which compares again.</summary>
    [RelayCommand]
    public void ReplaceTheirs()
    {
        if (IsOpen && Conflict is not null)
        {
            _pipeline.IsPreviewing = false;
            _edit!.TakeTheirs(isInBox: false);
            BoxAsked?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The technical block <paramref name="details"/>, and the text a save takes away once the person decided so.</summary>
    internal string? Details(string? details) => IsOpen && _edit is { GoesAway: { } theirs } edit && edit.IsChanged(Sent)
        ? $"{details}\n\nThis text goes away:\n{theirs}" : details;

    // Whom only their text mentions the pane does not know: read by id, once.
    private async Task NameAsync(MessageEdit edit, string theirs)
    {
        if (edit.ReadNames is { } read && _mentions?.Unnamed(theirs) is { Count: > 0 } people)
        {
            await read(people);
            Changed();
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
        Open(null);
        if (outcome == ActionOutcome.Sent || typed is not var (text, sent) || string.IsNullOrWhiteSpace(sent) || !edit.IsChanged(sent))
        {
            _kept.Remove(edit.Key);
            return;
        }

        _kept[edit.Key] = new(text, sent, edit.Began, [.. images.Rows]);
        const string Words = "Your text is kept until the app closes: Edit opens it again.";
        if (edit.State is EditClosed closed)
        {
            _pipeline.ReportFailure($"Not saved: {closed.Reason} Your text is kept until the app closes.", CopyOf(text.Text));
        }
        else if (outcome == ActionOutcome.Cancelled)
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
        if (Conflict is { } conflict && conflict != _shownConflict)
        {
            _shownConflict = conflict;
            Naming = NameAsync(_edit!, conflict.Theirs);
        }

        Changed();
        _pipeline.WarningChanged();
    }
}
