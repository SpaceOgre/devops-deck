using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// The one way the app writes to Azure DevOps: <see cref="RunAsync"/> shows the action (<see cref="Pending"/>,
/// which the window draws as a <c>ConfirmDialog</c>), waits for <see cref="Confirm"/> or <see cref="Cancel"/>,
/// sends, reports the result in <see cref="LastResult"/> and refreshes the data the action changed. Holds no
/// Avalonia types: tests confirm or cancel by calling the methods. One action at a time.
/// </summary>
public sealed partial class ActionPipeline : ObservableObject
{
    private readonly Lock _gate = new();
    private TaskCompletionSource<bool>? _decision;
    private TaskCompletionSource<ActionRequest> _nextPending = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The action waiting for the user's answer, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming), nameof(PendingDetails), nameof(HasComment), nameof(CanPreview))]
    [NotifyPropertyChangedFor(nameof(PendingForm), nameof(PendingWarning), nameof(PendingIsDestructive), nameof(PendingConfirmsOnEnter))]
    [NotifyPropertyChangedFor(nameof(PendingRequiredName), nameof(PendingReadyText), nameof(TypedNameLabel), nameof(CanConfirm))]
    [NotifyPropertyChangedFor(nameof(PendingTitle), nameof(PendingConsequence), nameof(PendingConfirmText), nameof(PendingShowsDetails))]
    [NotifyPropertyChangedFor(nameof(PendingCheckText), nameof(PendingCanGoBack), nameof(PendingCancelText), nameof(PendingOfferText))]
    [NotifyPropertyChangedFor(nameof(PendingSubject), nameof(PendingSubjectCode), nameof(PendingRequestText), nameof(PendingShowsRequest))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(CancelCommand), nameof(TogglePreviewCommand))]
    [NotifyCanExecuteChangedFor(nameof(EscapeCommand))]
    public partial ActionRequest? Pending { get; private set; }

    /// <summary>Whether an action is being sent.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    public partial bool IsSending { get; private set; }

    /// <summary>The result of the last action that ran, until the next one starts or it is dismissed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult), nameof(ResultSucceeded), nameof(ResultFailed), nameof(PendingUndo))]
    public partial ActionResult? LastResult { get; private set; }

    partial void OnLastResultChanged(ActionResult? value) => LastResult = Kept.On(value);

    /// <summary>The Undos every notice keeps, such as a discarded draft's.</summary>
    public KeptUndos Kept { get; } = new();

    public PageOffers Pages => field ??= new PageOffers(this);

    /// <summary>What the toast says while an action is sent.</summary>
    [ObservableProperty]
    public partial string SendingMessage { get; private set; } = DefaultSendingMessage;

    public bool IsConfirming => Pending is not null;

    /// <summary>
    /// The comment typed in the dialog, for an action that takes one (<see cref="ActionRequest.Comment"/>); empty when a
    /// dialog opens. Sent as typed; the action decides what an empty one means.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingDetails), nameof(IsPreviewEmpty), nameof(PreviewMarkdown))]
    [NotifyPropertyChangedFor(nameof(PendingRequestText), nameof(PendingShowsRequest), nameof(PendingMentionsText), nameof(PendingReadyText))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string Comment { get; set; } = string.Empty;

    /// <summary>
    /// Whether a message dialog shows the typed message rendered (Preview) instead of the box it is typed in (Write).
    /// Write when a dialog opens; only a message (<see cref="CanPreview"/>) has a preview. Both have Confirm and Cancel.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewMarkdown))]
    public partial bool IsPreviewing { get; set; }

    /// <summary>
    /// What the preview renders: the message while <see cref="IsPreviewing"/>, else nothing, so typing in Write renders
    /// nothing unseen.
    /// </summary>
    public string PreviewMarkdown => IsPreviewing ? SentComment : string.Empty;

    /// <summary>Whether the pending action's text is a message (a reply, a new comment), which has a preview.</summary>
    public bool CanPreview => Pending?.Comment?.IsMultiline == true;

    /// <summary>
    /// What the preview's mentions name (the page's known people, those chosen while typing); null: they show as typed.
    /// </summary>
    [ObservableProperty]
    public partial IMarkdownMentions? PreviewMentions { get; private set; }

    /// <summary>The open dialog's chosen mentions and suggestions, for a message that takes them; else null.</summary>
    [ObservableProperty]
    public partial MentionSession? Mentions { get; private set; }

    /// <summary>What is typed in now: the message, or a long text of the form.</summary>
    public MentionSession? Typing => Mentions ?? PendingForm?.Typing;

    /// <summary>The text as it is sent: <see cref="Comment"/>, with each chosen mention as <c>@&lt;GUID&gt;</c>.</summary>
    public string SentComment => Mentions?.Draft.Encode() ?? Comment;

    partial void OnCommentChanged(string value) => Mentions?.Draft.Update(value);

    // A person was chosen: the box's text is the same, what is sent is not, nor whether it can be.
    private void OnMentionMarked()
    {
        OnFormChanged(null, new(null));
        OnPropertyChanged(nameof(PreviewMarkdown));
    }

    /// <summary>Asks the view to open the suggestions for the text typed so far (<c>--action mention-suggest</c>).</summary>
    public event EventHandler? MentionSuggestRequested;

    /// <summary>Asks the view to choose the selected suggestion, as Tab does (<c>--action mention-pick</c>).</summary>
    public event EventHandler? MentionPickRequested;

    /// <summary>False when no open message takes mentions.</summary>
    public bool SuggestMentions()
    {
        if (Typing is null)
        {
            return false;
        }

        MentionSuggestRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Chooses the selected suggestion, or the one named (a person's name, <c>#4101</c>, <c>!4821</c>); false while the list is closed or has none such.</summary>
    public bool PickMention(string? name)
    {
        if (Typing?.Suggestions is not { IsOpen: true } suggestions || (name is not null && !suggestions.Select(name)))
        {
            return false;
        }

        MentionPickRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Searches all work items for what is typed, as the list's last row does (<c>--action mention-search</c>); false when that is not offered.</summary>
    public bool SearchMentions()
    {
        if (Typing?.Suggestions is not { SearchFor: not null } suggestions)
        {
            return false;
        }

        suggestions.Move(suggestions.Rows.Count + 1);
        MentionPickRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Nothing is typed yet: the preview says so instead of showing an empty box.</summary>
    public bool IsPreviewEmpty => string.IsNullOrWhiteSpace(Comment);

    /// <summary>Switches a message dialog between Write and Preview (Ctrl+Shift+P, or the dialog's two tabs).</summary>
    [RelayCommand(CanExecute = nameof(CanPreview))]
    public void TogglePreview() => IsPreviewing = CanPreview && !IsPreviewing;

    partial void OnIsPreviewingChanged(bool value)
    {
        if (value && !CanPreview)
        {
            IsPreviewing = false;
        }
    }

    /// <summary>
    /// What is typed in the dialog's name box, for a form or request that asks for a name (<see cref="ActionForm.RequiredName"/>: the
    /// environment, for a roll back on production); empty when a dialog opens.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm), nameof(PendingReadyText))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string TypedName { get; set; } = string.Empty;

    /// <summary>The pending action's form (Deploy, Redeploy, Roll back), or null.</summary>
    public ActionForm? PendingForm => Pending?.Form;

    /// <summary>The dialog's title: a form's review title while it reviews, else the action's.</summary>
    public string? PendingTitle => (Pending?.Form is { } form ? form.IsReviewing ? form.ReviewTitle : form.ChoicesTitle : null) ?? Pending?.Title;

    /// <summary>The dialog's consequence line: a form's while it reviews, else the action's.</summary>
    public string? PendingConsequence => (Pending?.Form is { } form ? form.IsReviewing ? form.ReviewConsequence : form.ChoicesConsequence : null) ?? Imaging.Consequence(Pending?.Consequence);

    /// <summary>The confirm button's text: the form's review button in its first step, else the action's.</summary>
    public string? PendingConfirmText => Pending?.Form is { IsReviewing: false, ReviewText: { } review } ? review : Pending?.Form?.ConfirmText ?? Imaging.ConfirmText ?? Pending?.ConfirmText;

    /// <summary>Whether the request shows: not while a form with a review step still shows its choices.</summary>
    public bool PendingShowsDetails => Pending?.Form is not { IsReviewing: false, ReviewText: not null };

    /// <summary>The check button's text while the check shows: null without a dry run, or before the review step.</summary>
    public string? PendingCheckText => PendingShowsDetails ? Pending?.Form?.DryRunText : null;

    /// <summary>Whether the dialog shows Back: a form in its review step.</summary>
    public bool PendingCanGoBack => Pending?.Form is { IsReviewing: true };

    /// <summary>The cancel button's text: the form's, else "Cancel".</summary>
    public string PendingCancelText => Pending?.Form?.CancelText ?? Pending?.CancelText ?? "Cancel";

    /// <summary>Back from a form's review to its choices.</summary>
    [RelayCommand]
    public void Back() => Pending?.Form?.Back();

    /// <summary>The dialog's offer beside the action (<see cref="ActionRequest.Offer"/>), or null.</summary>
    public string? PendingOfferText => Pending?.Offer?.Text;

    /// <summary>Does what the dialog offers; the dialog stays open.</summary>
    [RelayCommand]
    private Task RunOfferAsync() => Pending?.Offer?.Run() ?? Task.CompletedTask;

    /// <summary>The pending action's warning: its form's for the current choices, else its own.</summary>
    public string? PendingWarning => RemovedProject.Warning(Pending) ?? Drafting.Problem ?? (Pending is { Form: { } form } ? form.Warning : Pending?.Warning);

    internal void WarningChanged() => OnFormChanged(null, new(null));

    /// <summary>The images of the message shown.</summary>
    public DialogImages Imaging => field ??= new DialogImages(this);

    /// <summary>The text of Azure DevOps the message shown changes.</summary>
    public DialogEdit Editing => field ??= new DialogEdit(this);

    /// <summary>"Save as draft" of the dialog shown.</summary>
    public DialogDraft Drafting => field ??= new DialogDraft(this);

    /// <summary>Whether the pending action shows as a danger action: its form's for the current choices, else its own.</summary>
    public bool PendingIsDestructive => Pending is { Form: { } form } ? form.IsDestructive : Pending?.IsDestructive == true;

    /// <summary>Whether Enter on the focused confirm button confirms: false for a form or a request that says so (production).</summary>
    public bool PendingConfirmsOnEnter => Pending is not { } pending || (pending.Form?.ConfirmsOnEnter ?? pending.ConfirmsOnEnter);

    /// <summary>The name to type before Confirm enables, or null.</summary>
    public string? PendingRequiredName => Pending is { Form: { } form } ? form.RequiredName : Pending?.RequiredName;

    /// <summary>The name box's label: <c>Type Prod to confirm</c>; null when no name is asked for.</summary>
    public string? TypedNameLabel => PendingRequiredName is { } name ? $"Type {name} to confirm" : null;

    /// <summary>What must happen before Confirm enables (the dry run, the name), or null when it is enabled.</summary>
    public string? PendingReadyText => Pending?.Form?.ReadyText ?? Editing.Problem
        ?? (NameTyped() ? null : TypedNames.Ask(Pending?.Form?.RequiredNameOf ?? Pending?.RequiredNameOf ?? "environment", PendingRequiredName!, PendingConfirmText!));

    /// <summary>Whether <paramref name="typed"/> is <paramref name="name"/> (<see cref="TypedNames.Is"/>).</summary>
    public static bool IsTypedName(string? typed, string name) => TypedNames.Is(typed, name);

    private bool NameTyped() => PendingRequiredName is not { } name || IsTypedName(TypedName, name);

    /// <summary>Whether the pending action takes a comment.</summary>
    public bool HasComment => Pending?.Comment is not null;

    /// <summary>Whether Confirm can be pressed: a dialog is shown, and a message it requires is typed.</summary>
    public bool CanConfirm => Pending is { } pending && RemovedProject.Of(pending) is null
        && (pending.Comment?.Accepts(Comment) ?? true) && Imaging.Images?.Problem is null && Editing.Problem is null
        && (pending.Form is not { } form ? NameTyped()
            : form is { ReviewText: not null, IsReviewing: false } ? form.Problem is null : form.IsReady && NameTyped());

    /// <summary>The pending action's technical block as it will be sent with <see cref="Comment"/>.</summary>
    public string? PendingDetails => Editing.Details(Imaging.Details(Pending, SentComment));

    /// <summary>
    /// The setting "Show technical details": whether dialogs show the exact request. It changes what is shown, never what is
    /// sent or whether the pipeline asks.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingRequestText), nameof(PendingShowsRequest))]
    public partial bool ShowTechnicalDetails { get; set; }

    /// <summary>Whether the dialog shows the technical block now.</summary>
    public bool PendingShowsRequest => ShowTechnicalDetails && PendingShowsDetails && PendingDetails is { Length: > 0 };

    /// <summary>The technical block's text while it shows, else null, so nothing of it is in the dialog.</summary>
    public string? PendingRequestText => PendingShowsRequest ? PendingDetails : null;

    /// <summary>What the pending action is about, under the title.</summary>
    public string? PendingSubject => Pending?.ShownSubject;

    /// <summary>The code it is about, above <see cref="PendingSubject"/>, or null.</summary>
    public string? PendingSubjectCode => Pending?.SubjectCode;

    /// <summary>Who the message mentions as it would be sent, in words (<see cref="MentionSession.InWords"/>), or null when nobody.</summary>
    public string? PendingMentionsText => Editing.IsOpen ? Editing.MentionsText : Mentions?.InWords;

    public bool IsBusy => Pending is not null || IsSending;

    public bool HasResult => LastResult is not null;

    public bool ResultSucceeded => LastResult?.Succeeded == true;

    public bool ResultFailed => LastResult?.Succeeded == false;

    /// <summary>
    /// Asks (unless the action needs no confirmation), sends on confirm, reports and refreshes. Never throws for
    /// a failed send: the outcome says what happened and <see cref="LastResult"/> why.
    /// </summary>
    public Task<ActionOutcome> RunAsync(ActionRequest action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        // The one place that decides whether a request may skip the dialog: its kind, set only by ActionRequest's builders.
        // A direct write is one of DirectActions.Names (so the log names it by that alone), names its undo and has no
        // dialog's text or form; nothing else carries an undo or skips the dialog with a text or form.
        if (action.Kind == ActionKind.Direct
            && (!DirectActions.IsDirect(action.Name) || action.Undo is null || action.Comment is not null || action.Form is not null))
        {
            throw new ArgumentException("A direct action is one of DirectActions.Names, built with ActionRequest.ForDirectWrite, and names its undo.", nameof(action));
        }

        if (action.Kind != ActionKind.Direct && action.Undo is not null)
        {
            throw new ArgumentException("Only a direct action has an undo.", nameof(action));
        }

        // A guard only holds in the dialog: a request with one is never sent without it.
        if (action.Kind != ActionKind.Confirmed && (action.RequiredName is not null || !action.ConfirmsOnEnter))
        {
            throw new ArgumentException("Only a confirmed action can ask for a name or turn Enter off.", nameof(action));
        }

        if (action.Kind == ActionKind.Local && (action.Comment is not null || action.Form is not null))
        {
            throw new ArgumentException("A local action (copy, open in the browser) has no dialog's text or form.", nameof(action));
        }

        if (IsBusy)
        {
            ReportBusy();
            (action.Form as IDisposable)?.Dispose();
            return Task.FromResult(ActionOutcome.Busy);
        }

        var era = _undoEra;
        var run = WriteWithoutProject.IsRefused(this, action) ? Task.FromResult(ActionOutcome.NotSent)
            : action.Form?.AskedAsync(() => RunCoreAsync(action, cancellationToken), () => era == _undoEra && RemovedProject.Of(action) is null) ?? Imaging.AskedAsync(action, () => RunCoreAsync(action, cancellationToken));
        LastRun = run;
        return run;
    }

    /// <summary>Changes when the connection or profile does: what was built before is not sent.</summary>
    internal int Era => _undoEra;

    /// <summary>
    /// Runs several actions of one choice (tags ticked in one list) one after another, each through <see cref="RunAsync"/>
    /// as any other; the notice then says what happened to each, with each sent one's Undo under its tag's name. What is
    /// not sent is named: a cancelled one, and all that are left when another action takes its turn, the connection or
    /// profile changes, or a send fails on the connection itself (no answer, the sign-in).
    /// </summary>
    public async Task RunEachAsync(IReadOnlyList<(string Name, ActionRequest Action)> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var results = new List<ActionResult>(actions.Count);
        var undos = new List<ActionFollowUp>(actions.Count);
        var notSent = new List<string>();
        string? why = null;
        var era = _undoEra;
        var busy = false;
        for (var i = 0; i < actions.Count; i++)
        {
            var (name, action) = actions[i];

            // Checked before each send: the ones still waiting were built for the connection and profile of then.
            if (era != _undoEra)
            {
                why = "The connection or profile changed";
            }
            else
            {
                // Its result is taken as it is reported, before its refresh: whatever that starts may clear the notice.
                ActionResult? reported = null;
                var outcome = await RunAsync(action with
                {
                    Refresh = () =>
                    {
                        reported = LastResult;
                        action.Refresh?.Invoke();
                    },
                });
                if (outcome == ActionOutcome.Busy)
                {
                    (busy, why) = (true, "Another action was open");

                    // The busy notice holds the Undos still pending: this notice replaces it and keeps them.
                    undos.AddRange(PendingUndos.Where(u => !undos.Contains(u)).ToList());
                }
                else if (outcome == ActionOutcome.Cancelled)
                {
                    notSent.Add(name);
                    continue;
                }
                else if ((reported ?? LastResult) is { } result)
                {
                    results.Add(result);
                    if (result.FollowUp is { IsUndo: true } undo)
                    {
                        undos.Add(actions.Count > 1 ? undo with { Label = $"Undo {name}" } : undo);
                    }

                    if (result.ConnectionFailed && i < actions.Count - 1)
                    {
                        why = "Azure DevOps could not be reached or did not accept the sign-in";
                        i++;
                    }
                }
            }

            if (why is not null)
            {
                notSent.AddRange(actions.Skip(i).Select(a => a.Name));
                break;
            }
        }

        // One result of one action is its notice as it stands, and a cancelled single action says nothing.
        if (actions.Count == 1 && why is null)
        {
            return;
        }

        var lines = results.Select(r => r.Message).ToList();
        if (notSent.Count > 0)
        {
            lines.Add($"{(why is null ? string.Empty : why + ". ")}Not sent: {string.Join(", ", notSent)}.");
        }

        // Undos from before a connection or profile change are refused: not offered.
        var offered = era == _undoEra ? undos : [];
        var notice = new ActionResult(notSent.Count == 0 && results.All(r => r.Succeeded), string.Join("\n", lines))
        {
            FollowUp = offered.Count > 0 ? offered[0] : null,
            MoreUndos = [.. offered.Skip(1)],
        };
        LastResult = notice;

        // The other action clears the notice when it starts: this one's Undos stay offered after it.
        if (busy && IsBusy)
        {
            _ = KeepUndosAsync(LastRun, offered, era, notice);
        }
    }

    /// <summary>
    /// The last action started (completed before the first), so a caller that did not await it, or a test, can wait until it has ended.
    /// </summary>
    public Task<ActionOutcome> LastRun { get; private set; } = Task.FromResult(ActionOutcome.Cancelled);

    private async Task<ActionOutcome> RunCoreAsync(ActionRequest action, CancellationToken cancellationToken)
    {
        LastResult = null;
        var sentComment = string.Empty;
        if (action.RequiresConfirmation)
        {
            _decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Mentions = null;
            Comment = string.Empty;
            Mentions = Editing.Open(action.Comment) ?? (action.Comment?.Mentions is { } lookup ? new MentionSession(lookup) : null);
            Mentions?.Draft.Marked += OnMentionMarked;
            PreviewMentions = Mentions is { } session
                ? new ChosenMentions(session.Draft, action.Comment!.PreviewMentions)
                : action.Comment?.PreviewMentions;
            Drafting.Open(action.Comment?.Draft, Imaging.TakeAgain() ?? Editing.Begin());
            TypedName = string.Empty;
            IsPreviewing = false;
            Watch(action.Form);
            Pending = action;
            TaskCompletionSource<ActionRequest> asked;
            lock (_gate)
            {
                asked = _nextPending;
                _nextPending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            asked.SetResult(action);
            bool confirmed;
            try
            {
                confirmed = await _decision.Task.WaitAsync(cancellationToken);
                sentComment = SentComment;
            }
            catch (OperationCanceledException)
            {
                confirmed = false;
            }
            finally
            {
                _decision = null;
                Watch(null);
                Pending = null;
                Mentions = null;
                PreviewMentions = null;
                IsPreviewing = false;
            }

            if (!confirmed)
            {
                LastResult ??= Kept.Notice();
                return ActionOutcome.Cancelled;
            }
        }

        if (action.IsQuestion)
        {
            Log.Info("action", $"{NameOf(action)}: answered.");
            LastResult ??= Kept.Notice();
            return ActionOutcome.Sent;
        }

        SendingMessage = action.SendingMessage ?? DefaultSendingMessage;
        var wrote = action.Kind == ActionKind.Local ? null : TrackWrite?.Invoke(action.Form?.ScopeKey ?? action.ScopeKey ?? NameOf(action), action.Connection);
        IsSending = true;
        try
        {
            await Editing.SendAsync(action, sentComment, cancellationToken);
            wrote?.Invoke(null);
            var done = action.Form?.SuccessMessage ?? action.Comment?.Edit?.Done(action.SuccessMessage) ?? action.SuccessMessage ?? "Done.";
            var followUp = action.Undo is { } undo ? UndoOf(undo, action.UndoBlocked, action.Connection) with { Done = done } : action.Form?.FollowUp;
            LastResult = Pages.AddTo(new ActionResult(true, done) { FollowUp = followUp }, action);
            Log.Info("action", $"{NameOf(action)}: sent.");
        }
        catch (ActionDoneWithoutUndoException ex)
        {
            // Sent and accepted, but its answer gives no way back: said in its words, no Undo; the data is read again.
            wrote?.Invoke(null);
            LastResult = new ActionResult(true, ex.Message);
            Log.Info("action", $"{NameOf(action)}: sent; no undo.");
            action.Refresh?.Invoke();
            return ActionOutcome.Sent;
        }
        catch (ActionNotSentException ex)
        {
            // Nothing was sent: what the dialog showed is no longer the request to send. Said in its words (what to do
            // instead); the data is read again so the next try builds the right request.
            LastResult = new ActionResult(false, ex.Message);
            Log.Info("action", $"{NameOf(action)}: not sent.");
            action.Refresh?.Invoke();
            return ActionOutcome.NotSent;
        }
        catch (ActionAlreadyDoneException ex)
        {
            // Nothing of this action to undo: said in its words, no Undo; the data is read again as after a success.
            LastResult = new ActionResult(true, ex.Message);
            Log.Info("action", $"{NameOf(action)}: already done.");
            action.Refresh?.Invoke();
            return ActionOutcome.Sent;
        }
        catch (AdoApiException ex)
        {
            wrote?.Invoke(ex);
            LastResult = new ActionResult(false, ex.Message) { ConnectionFailed = ActionResult.IsAboutTheConnection(ex) };
            Log.Warning("action", $"{NameOf(action)}: failed: {LogText.Failure(ex)}");
            return ActionOutcome.Failed;
        }
        catch (ActionFailedException ex)
        {
            // Part of it was accepted: the refusal of the rest says nothing about the scope.
            if (!ex.PartWay && !ex.IsBeforeWrite && ex.InnerException is AdoApiException refusal)
            {
                wrote?.Invoke(refusal);
            }

            LastResult = new ActionResult(false, ex.Message) { ConnectionFailed = ActionResult.IsAboutTheConnection(ex.InnerException as AdoApiException) };
            // In the action's own words: the log keeps the facts of the Azure DevOps error under it, never the words, and
            // says "part-way" only when earlier requests of the action were already sent.
            Log.Warning("action", $"{NameOf(action)}: failed{(ex.PartWay ? " part-way" : string.Empty)}: {(ex.InnerException is AdoApiException inner ? LogText.Failure(inner) : "see the toast")}");
            if (ex.ReadAgain)
            {
                action.Refresh?.Invoke();
            }

            return ActionOutcome.Failed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LastResult = new ActionResult(false, "Cancelled before Azure DevOps answered; check whether the change went through.");
            Log.Warning("action", $"{NameOf(action)}: cancelled before Azure DevOps answered.");
            return ActionOutcome.Failed;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Not from Azure DevOps (a bug, the browser would not start): say so without details that could carry
            // anything sensitive.
            LastResult = new ActionResult(false, $"It failed unexpectedly ({ex.GetType().Name}).");
            Log.Error("action", $"{NameOf(action)}: failed unexpectedly: {ex.GetType().Name}");
            return ActionOutcome.Failed;
        }
        finally
        {
            IsSending = false;
        }

        action.Refresh?.Invoke();
        return ActionOutcome.Sent;
    }

    // The toast's Undo for a direct write: the opposite action, built when pressed (from the data as it is then) and sent
    // through the pipeline like any action. An Undo from before a connection or profile change (ForgetUndo) is refused, and
    // so is one whose subject no longer takes writes (`blocked`'s reason: a pull request completed or abandoned since).
    private ActionFollowUp UndoOf(Func<ActionRequest> undo, Func<string?>? blocked, ActiveConnection? connection)
    {
        var era = _undoEra;
        return new("Undo", () =>
        {
            if (era != _undoEra)
            {
                ReportFailure("Undo is no longer possible: the connection or profile changed since.");
                return;
            }

            if (blocked?.Invoke() is { } reason)
            {
                ReportFailure($"Undo is not sent: {reason}");
                return;
            }

            var request = undo().OrOn(connection);
            _ = RunAsync(blocked is null || request.UndoBlocked is not null ? request : request with { UndoBlocked = blocked });
        })
        { IsUndo = true };
    }

    private int _undoEra;

    /// <summary>
    /// Forgets the toast's Undo (and the toast with it): the connection or the profile changed, so an Undo built for the
    /// old one must not be sent. One still held (by a palette entry built before) is refused when run.
    /// </summary>
    public void ForgetUndo()
    {
        _undoEra++;
        LastResult = Kept.WithoutRefused(LastResult);
    }

    /// <summary>
    /// The last result's Undo, when the last action was a direct write that succeeded (kept on a "Finish the open action
    /// first" notice that followed it), or null: the palette lists it as
    /// "Undo: …" so it is reached without the mouse.
    /// </summary>
    public ActionFollowUp? PendingUndo => PendingUndos is [var first, ..] ? first : null;

    /// <summary>Every Undo the notice offers: one, or a batch's each.</summary>
    public IReadOnlyList<ActionFollowUp> PendingUndos =>
        LastResult is not { } result ? []
        : result.FollowUp is { IsUndo: true } undo ? [undo, .. result.MoreUndos]
        : result.MoreUndos;

    private ActionForm? _watched;

    // The dialog follows the pending form: its details, warning, style and Confirm change with its choices and dry run.
    private void Watch(ActionForm? form)
    {
        _watched?.PropertyChanged -= OnFormChanged;
        _watched = form;
        _watched?.PropertyChanged += OnFormChanged;
    }

    private void OnFormChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(PendingDetails));
        OnPropertyChanged(nameof(PendingWarning));
        OnPropertyChanged(nameof(PendingIsDestructive));
        OnPropertyChanged(nameof(PendingConfirmsOnEnter));
        OnPropertyChanged(nameof(PendingRequiredName));
        OnPropertyChanged(nameof(TypedNameLabel));
        OnPropertyChanged(nameof(PendingReadyText));
        OnPropertyChanged(nameof(PendingMentionsText));
        OnPropertyChanged(nameof(PendingTitle));
        OnPropertyChanged(nameof(PendingConsequence));
        OnPropertyChanged(nameof(PendingConfirmText));
        OnPropertyChanged(nameof(PendingShowsDetails));
        OnPropertyChanged(nameof(PendingCheckText));
        OnPropertyChanged(nameof(PendingCanGoBack));
        OnPropertyChanged(nameof(PendingSubject));
        OnPropertyChanged(nameof(PendingRequestText));
        OnPropertyChanged(nameof(PendingShowsRequest));
        OnPropertyChanged(nameof(CanConfirm));
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Completes when the pending form's dry run, if one runs, has ended (screenshots wait for it).</summary>
    public Task WhenFormIdleAsync() => Drafting.Ending is { IsCompleted: false } ending ? ending : Pending?.Form?.WhenCheckedAsync() ?? Imaging.Adding ?? Editing.Looking ?? Mentions?.Suggestions.WhenLoadedAsync() ?? Task.CompletedTask;

    /// <summary>Told that the person pressed an action, before anything is read for it. Null: nobody needs to know.</summary>
    public Action? Pressed { get; set; }

    /// <summary>Told a write's name (or its <see cref="ActionRequest.ScopeKey"/>) and its project before it is sent; what it returns is told
    /// how it ended (<c>TokenAccess.Track</c>: which scopes the app has seen work). Null: nothing is kept (tests).</summary>
    public Func<string, ActiveConnection?, Action<AdoApiException?>?>? TrackWrite { get; set; }

    private const string DefaultSendingMessage = "Sending to Azure DevOps…";

    /// <summary>Where sent and failed actions are logged, by name only (<see cref="ActionRequest.Name"/>).</summary>
    public IAppLog Log { get; set; } = NullAppLog.Instance;

    private static string NameOf(ActionRequest action) => action.Name ?? action.Title;

    /// <summary>Who is signed in, for an action that needs it (my vote, assign to me). When Azure DevOps cannot say, reports
    /// that nothing was sent and returns null.</summary>
    public async Task<SignedInUser?> SignedInUserAsync(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        try
        {
            return await connection.GetSignedInUserAsync();
        }
        catch (AdoApiException ex)
        {
            ReportUnknownUser(ex);
            return null;
        }
    }

    /// <summary>My identity id for an action (the saved one needs no request); null, reported, when it cannot be read.</summary>
    public async Task<Guid?> UserIdAsync(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        try
        {
            return await connection.GetUserIdAsync();
        }
        catch (AdoApiException ex)
        {
            ReportUnknownUser(ex);
            return null;
        }
    }

    /// <summary>
    /// Completes with the action waiting for confirmation: the one shown now, else the next one asked. For callers
    /// (tests, screenshots) that started an action without awaiting it and need its dialog.
    /// </summary>
    public Task<ActionRequest> WhenConfirmingAsync()
    {
        lock (_gate)
        {
            return Pending is { } pending ? Task.FromResult(pending) : _nextPending.Task;
        }
    }

    /// <summary>Sends the pending action.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirm))]
    public void Confirm()
    {
        if (!CanConfirm)
        {
            return;
        }

        // A form with a review step: its first button shows the review, and nothing is decided yet.
        if (Pending?.Form is { ReviewText: not null, IsReviewing: false } form)
        {
            form.Review();
            return;
        }

        if (!Drafting.Confirmed())
        {
            _decision?.TrySetResult(true);
        }
    }

    /// <summary>Drops the pending action; nothing is sent.</summary>
    [RelayCommand(CanExecute = nameof(IsConfirming))]
    public void Cancel() => _decision?.TrySetResult(false);

    /// <summary>Whether the view took Esc: an input method composes (the key is its own), or a field's open list was closed.</summary>
    public Func<bool>? ViewTakesEscape { get; set; }

    /// <summary>
    /// Esc: the view's when it takes it, else closes the list of suggestions or the form's own when one is open, else
    /// cancels the dialog. The window binds the key to this: a key binding runs before the key reaches the box, so the box could not keep it from the dialog.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsConfirming))]
    public void Escape()
    {
        if (ViewTakesEscape?.Invoke() == true)
        {
            return;
        }

        if (Typing?.Suggestions is { IsShown: true } suggestions)
        {
            suggestions.Dismiss();
        }
        else if (Pending?.Form?.TakesEscape() != true)
        {
            Cancel();
        }
    }

    [RelayCommand]
    public void DismissResult()
    {
        Kept.Clear();
        LastResult = null;
    }

    /// <summary>Runs the result toast's follow-up (open the run just started beside), then dismisses the toast.</summary>
    [RelayCommand]
    public void RunFollowUp()
    {
        if (LastResult?.FollowUp is { IsUndo: true } undo)
        {
            RunUndo(undo);
            return;
        }

        var followUp = LastResult?.FollowUp;
        LastResult = null;
        followUp?.Run();
        LastResult ??= IsBusy ? null : Kept.Notice();
    }

    /// <summary>Whether the app works with several projects: a write then names its own (<see cref="ActionRequest.Connection"/>).</summary>
    internal Func<bool> HasSeveralProjects { get; set; } = () => false;

    /// <summary>What an action started while another is open or being sent says; nothing is sent.</summary>
    public const string FinishTheOpenActionFirst = "Finish the open action first: nothing was sent.";

    /// <summary>
    /// Another action is open or being sent: says so in the one notice, which keeps an earlier notice's Undo (nothing ran,
    /// so the way back of what ran before is still offered). The pipeline says it for a run it refuses; a caller that
    /// refuses before asking it (the same action still running) says it here.
    /// </summary>
    public void ReportBusy() => ReportBusy(PendingUndo);

    private void ReportBusy(ActionFollowUp? undo) => LastResult = new ActionResult(false, FinishTheOpenActionFirst)
    {
        FollowUp = undo,
        MoreUndos = [.. PendingUndos.Where(u => !ReferenceEquals(u, undo))],
    };

    /// <summary>
    /// Runs a direct action's Undo (the toast's button, the palette's "Undo: …", which holds the one it listed): while
    /// another action is open or being sent nothing is sent, the notice says so and keeps this Undo for afterwards.
    /// </summary>
    public void RunUndo(ActionFollowUp undo)
    {
        ArgumentNullException.ThrowIfNull(undo);
        if (IsBusy)
        {
            ReportBusy(undo);
            return;
        }

        var others = PendingUndos.Where(u => !ReferenceEquals(u, undo)).ToList();
        LastResult = null;
        undo.Run();
        _ = KeepUndosAsync(LastRun, others, _undoEra, KeptUndos.After(undo, others), undo.Label);
    }

    /// <summary>Runs one of a batch's other Undos (the toast's buttons beside the first).</summary>
    [RelayCommand]
    public void RunOtherUndo(ActionFollowUp? undo)
    {
        if (undo is not null)
        {
            RunUndo(undo);
        }
    }

    // Undos still to offer once `run` has said what it did: a batch's others after one was pressed, or all of them after
    // the action that came between (`notice` is shown again when that one says nothing: it was cancelled). The first is
    // always FollowUp, and the way back of a named Undo keeps its name.
    private async Task KeepUndosAsync(Task run, IReadOnlyList<ActionFollowUp> others, int era, ActionResult? notice, string? label = null)
    {
        await run;
        if (IsBusy || era != _undoEra)
        {
            return;
        }

        if (LastResult is not { } result || (result.IsOnlyKept && notice is not null))
        {
            LastResult = notice ?? Kept.Notice();
            return;
        }

        LastResult = result.WithUndos(others, label);
    }

    /// <summary>Reports a failure that happened before an action could be built (who am I could not be read).</summary>
    public void ReportFailure(string message, ActionFollowUp? followUp = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        LastResult = new ActionResult(false, message) { FollowUp = followUp };
    }

    /// <summary>Puts <paramref name="earlier"/>, when it is a failure, first in the notice of what a caller ran right after it.</summary>
    public void KeepFailure(ActionResult? earlier) => LastResult = ActionResult.WithFailure(earlier, LastResult);

    /// <summary>Offers <paramref name="earlier"/> beside what was just reported, whose own Undo is then called <paramref name="label"/>.</summary>
    public void KeepUndos(IReadOnlyList<ActionFollowUp> earlier, string label) => LastResult = LastResult?.WithUndos(earlier, label);

    /// <summary>
    /// Reports something done on this computer only (a run hidden), with Undo in the notice and the palette (<see cref="PendingUndo"/>):
    /// <paramref name="undo"/> is refused after the connection or profile changed, as a direct write's is. Nothing was sent.
    /// </summary>
    public void ReportLocal(string message, Action undo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        ArgumentNullException.ThrowIfNull(undo);
        var era = _undoEra;
        var followUp = new ActionFollowUp("Undo", () =>
        {
            if (era != _undoEra)
            {
                ReportFailure("Undo is no longer possible: the connection or profile changed since.");
                return;
            }

            undo();
        })
        { IsUndo = true, Done = message };
        LastResult = new ActionResult(true, message) { FollowUp = followUp };
    }

    /// <summary>Reports something done without a confirm dialog (a profile applied), in the same toast as an action's result.</summary>
    /// <param name="message">What was done.</param>
    /// <param name="followUp">A button on the toast (Discard for a profile draft left unapplied), or null.</param>
    public void ReportSuccess(string message, ActionFollowUp? followUp = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        LastResult = new ActionResult(true, message) { FollowUp = followUp };
    }

    private void ReportUnknownUser(AdoApiException ex) =>
        ReportFailure($"Could not read who you are signed in as, so nothing was sent. {ex.Message}");
}
