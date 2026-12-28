using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>Where an <see cref="ActionForm"/>'s dry run stands.</summary>
public enum DryRunState
{
    /// <summary>Not run yet for the choices shown (or the form has none).</summary>
    NotChecked,

    /// <summary>Running now.</summary>
    Checking,

    /// <summary>Accepted for exactly the request shown.</summary>
    Passed,

    /// <summary>Refused (or failed) for the request it was run with: nothing else is sent.</summary>
    Refused,

    /// <summary>It passed, but a choice changed since: it must run again before Confirm enables.</summary>
    Changed,
}

/// <summary>
/// A two-phase action (<see cref="ActionRequest.ForForm"/>): a form of choices (a mode, a version, the parts), an optional
/// validation call (a dry run, <see cref="DryRunAsync"/>), then the send. Holds no Avalonia type: the slice's form view model
/// derives from it and its view (registered with <c>AddView</c>) draws the choices; <c>ConfirmDialog</c> draws the rest.
/// <para>
/// The rules, kept here so every form gets them: the request shown (<see cref="Details"/>) is always the one the current
/// choices would send; with a dry run, Confirm (<see cref="IsReady"/>) enables only after the dry run accepted exactly that
/// request, and any change of choice after it disables Confirm again; a refused or failed dry run sends nothing else;
/// <see cref="SendAsync"/> refuses to send anything that is not ready, so no caller can go round the check.
/// </para>
/// </summary>
public abstract partial class ActionForm : ObservableObject
{
    private string? _checkedDetails;
    private int _checks;

    protected ActionForm()
    {
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => HasDryRun && State != DryRunState.Checking && Problem is null);
    }

    /// <summary>The requests the current choices send, in order (method, address, body), as the dialog shows them.</summary>
    public abstract IReadOnlyList<WriteRequest> Requests { get; }

    /// <summary>What it is about, in plain words under the title: <c>orders-api · Prod</c>.</summary>
    public abstract string Subject { get; }

    /// <summary><see cref="Subject"/> as the dialog shows it now, or null when the title or facts already say it.</summary>
    public virtual string? ShownSubject => Subject;

    /// <summary>The requests as the dialog shows them (with technical details on): what Confirm sends.</summary>
    public string Details => ActionRequest.Show(Requests);

    // What a dry run answered for: the requests and what they were said to be about.
    private string Fingerprint => $"{Details}\n\n{Subject}";

    /// <summary>A warning for the current choices (an older version than the environment runs), or null.</summary>
    public virtual string? Warning => null;

    /// <summary>Whether the current choices make it a danger action (the dialog's danger style).</summary>
    public virtual bool IsDestructive => false;

    /// <summary>
    /// Whether Enter on the focused confirm button confirms. False on production: Enter does nothing there,
    /// and only a click on Confirm, or Space while it has the focus, confirms.
    /// </summary>
    public virtual bool ConfirmsOnEnter => true;

    /// <summary>
    /// A name the user must type exactly before Confirm enables (the environment's, for a roll back on production), or
    /// null. Compared ordinally (case counts); white space at either end of what is typed is ignored.
    /// </summary>
    public virtual string? RequiredName => null;

    /// <summary>What <see cref="RequiredName"/> names, as <see cref="ActionRequest.RequiredNameOf"/>.</summary>
    public virtual string RequiredNameOf => "environment";

    /// <summary>One line beside the name's box that says why it is asked for, or null.</summary>
    public virtual string? RequiredNameWhy => null;

    /// <summary>What the dialog calls its cancel button, or null for "Cancel" (<c>Back to the plan</c>).</summary>
    public virtual string? CancelText => null;

    /// <summary>The confirm button's text while it follows the choices (<c>Publish 3</c>), or null for the action's.</summary>
    public virtual string? ConfirmText => null;

    /// <summary>Why the current choices cannot be sent (nothing picked, a part the source run did not build), or null.</summary>
    public virtual string? Problem => null;

    /// <summary>Whether a dry run must accept the request before Confirm enables.</summary>
    public bool HasDryRun => DryRunText is not null;

    /// <summary>
    /// The first step's button (<c>Review and create</c>) for a form with a review step, else null. Such a form shows only its
    /// choices first; the button (or Ctrl+Enter) then shows the review (the request, the check and Confirm, with Back), and
    /// the dry run starts there by itself.
    /// </summary>
    public virtual string? ReviewText => null;

    /// <summary>What the line beside the buttons says while the choices show and nothing is wrong with them (<c>2 fields changed</c>), or null.</summary>
    protected virtual string? ChoicesText => null;

    /// <summary>Esc: whether the form used it itself (it closed a list of its own), so the dialog stays open.</summary>
    public virtual bool TakesEscape() => false;

    /// <summary>The dialog's title while the choices show, for a form that shows something else in their place; null keeps the action's.</summary>
    public virtual string? ChoicesTitle => null;

    /// <summary>The dialog's consequence line while the choices show, or null to keep the action's.</summary>
    public virtual string? ChoicesConsequence => null;

    /// <summary>The long text whose suggestions are open, else the one an <c>--action</c> wrote last or would write in; null: none takes mentions.</summary>
    public virtual MentionSession? Typing => null;

    /// <summary>The dialog's title while reviewing, or null to keep the action's.</summary>
    public virtual string? ReviewTitle => null;

    /// <summary>The dialog's consequence line while reviewing, or null to keep the action's.</summary>
    public virtual string? ReviewConsequence => null;

    /// <summary>Whether the review step is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsReady), nameof(ReadyText))]
    public partial bool IsReviewing { get; private set; }

    /// <summary>Whether the choices are shown: always, for a form without a review step.</summary>
    public bool IsChoosing => !IsReviewing;

    /// <summary>
    /// Shows the review of the current choices (a form with a <see cref="ReviewText"/> and nothing wrong with them). A form whose
    /// first button does a step of its own (choosing a tag's commit) does that instead.
    /// </summary>
    public virtual void Review()
    {
        if (ReviewText is null || Problem is not null || IsReviewing)
        {
            return;
        }

        IsReviewing = true;
        if (HasDryRun && State != DryRunState.Passed)
        {
            CheckCommand.Execute(null);
        }
    }

    /// <summary>Back from the review to the choices, which stay as they were.</summary>
    public void Back() => IsReviewing = false;

    /// <summary>The action's button (<c>Deploy</c>), as <see cref="ActionRequest.ForForm"/> was given it.</summary>
    internal string ButtonLabel { get; set; } = string.Empty;

    // What the button says now: the lines that tell the person to press it name it so.
    private string ConfirmWord => ConfirmText ?? ButtonLabel;

    /// <summary>The check's result when the dry run is accepted.</summary>
    protected virtual string PassedMessage => $"Azure DevOps accepted the dry run: it created no run. {ConfirmWord} now sends it for real.";

    /// <summary>What a refused check says before Azure DevOps's own message.</summary>
    protected virtual string RefusedMessage => "Azure DevOps refused the dry run; nothing else was sent.";

    /// <summary>What a check without an answer (no network, a timeout) says before the reason.</summary>
    protected virtual string UnansweredMessage => "Azure DevOps did not answer the dry run; nothing else was sent.";

    // The last check ended without Azure DevOps refusing anything: no answer, or the app stopped it itself.
    private bool _wasNotAnswered;

    /// <summary>The check button's text (<c>Check (dry run)</c>), or null for a form without a dry run.</summary>
    public virtual string? DryRunText => null;

    /// <summary>What the dialog says instead of a check when the form has none (a stage retry has no dry run), or null.</summary>
    public virtual string? NoDryRunNote => null;

    /// <summary>Where the dry run stands for the request shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(ReadyText), nameof(IsChecking), nameof(CheckPassed), nameof(CheckRefused))]
    public partial DryRunState State { get; private set; }

    /// <summary>The dry run's result in words: accepted, or Azure DevOps's safe error message; null before one.</summary>
    [ObservableProperty]
    public partial string? CheckMessage { get; private set; }

    public bool IsChecking => State == DryRunState.Checking;

    public bool CheckPassed => State == DryRunState.Passed;

    public bool CheckRefused => State == DryRunState.Refused;

    /// <summary>Runs the dry run for the request shown (the dialog's check button, <c>--action check</c>).</summary>
    public IAsyncRelayCommand CheckCommand { get; }

    /// <summary>
    /// Whether the current choices can be sent: nothing is wrong with them, and with a dry run it accepted exactly the
    /// request shown. The name to type (<see cref="RequiredName"/>) is the pipeline's to check.
    /// </summary>
    public bool IsReady => Problem is null
        && (ReviewText is null || IsReviewing)
        && (!HasDryRun || (State == DryRunState.Passed && string.Equals(_checkedDetails, Fingerprint, StringComparison.Ordinal)));

    /// <summary>What has to happen before Confirm enables, or null when it is enabled: the line beside the buttons (<see cref="ChoicesText"/> on the choices).</summary>
    public string? ReadyText => Problem
        ?? (ReviewText is not null && !IsReviewing ? ChoicesText
            : !HasDryRun || IsReady ? null
            : State switch
            {
                DryRunState.Checking => $"The dry run is running; {ConfirmWord} enables once Azure DevOps accepts it.",
                DryRunState.Refused => _wasNotAnswered
                    ? "The check did not go through, so nothing can be sent. Check again."
                    : "Azure DevOps refused the dry run, so nothing can be sent. Change the choices and check again.",
                DryRunState.Changed => $"The choices changed since the dry run: check again before {ConfirmWord} enables.",
                DryRunState.NotChecked or DryRunState.Passed => $"{DryRunText} first: {ConfirmWord} enables once Azure DevOps accepts exactly these choices.",
            });

    /// <summary>What the toast says once sent (the run started); the form sets it in <see cref="SendCoreAsync"/>.</summary>
    public string? SuccessMessage { get; protected set; }

    /// <summary>A button on the toast once sent (open the new run beside), or null.</summary>
    public ActionFollowUp? FollowUp { get; protected set; }

    /// <summary>
    /// Sets a choice by name for <c>--action</c> (a screenshot fills the dialog as a user would); false when the form has no
    /// such choice or the value is not one of its options.
    /// </summary>
    public virtual bool Fill(string name) => false;

    /// <summary>Sends the current choices. Throws <see cref="ActionFailedException"/>, and sends nothing, when they are not ready.</summary>
    public Task SendAsync(CancellationToken cancellationToken)
    {
        if (!IsReady)
        {
            throw new ActionFailedException(
                $"Nothing was sent: {ReadyText ?? "the request is not ready."}");
        }

        return SendCoreAsync(cancellationToken);
    }

    /// <summary>Sends exactly <see cref="Requests"/>.</summary>
    protected abstract Task SendCoreAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The write's name for the token's scopes when it follows the choices, else null (<see cref="ActionRequest.ScopeKey"/> then).
    /// </summary>
    public virtual string? ScopeKey => null;

    /// <summary>
    /// Set by a send that did not go through and that the person can put right in the same dialog: it opens again, as it was
    /// left, and the form says why. Never sends anything by itself.
    /// </summary>
    protected bool AsksAgain { get; set; }

    /// <summary>Asks with <paramref name="ask"/>, and again for as long as the send says so (<see cref="AsksAgain"/>) and <paramref name="goesOn"/>
    /// does: never for a connection that was replaced while it was sent.</summary>
    internal async Task<ActionOutcome> AskedAsync(Func<Task<ActionOutcome>> ask, Func<bool> goesOn)
    {
        try
        {
            ActionOutcome outcome;
            do
            {
                AsksAgain = false;
                outcome = await ask();
            }
            while (AsksAgain && goesOn());

            return outcome;
        }
        finally
        {
            // Sent or not, its dialog does not open again: what it reads and listens to is let go.
            (this as IDisposable)?.Dispose();
        }
    }

    /// <summary>The dry run of the request shown; only called when <see cref="HasDryRun"/>. Throws <see cref="AdoApiException"/> when refused.</summary>
    protected virtual Task DryRunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Runs first in a check, before the request it is for is taken: a form whose request depends on something that can change
    /// in Azure DevOps (a branch's latest commit) reads it again here and shows it, so the dry run, and then the send, is for
    /// what the dialog shows. Throws <see cref="ActionNotSentException"/> to stop the check: its message is shown, no dry run
    /// is sent.
    /// </summary>
    protected virtual Task PrepareDryRunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Call after a send whose outcome is not known (a timeout, a server error, an answer that could not be read): the run
    /// may exist, so the passed dry run no longer counts and Confirm stays off until a new one passes.
    /// </summary>
    protected void RequireDryRunAgain()
    {
        _checkedDetails = null;
        State = DryRunState.NotChecked;
        CheckMessage = null;
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(ReadyText));
        CheckCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Call after any choice changed: the request shown follows, and a passed dry run no longer counts.</summary>
    protected void ChoicesChanged()
    {
        if (State is DryRunState.Passed or DryRunState.Refused && !string.Equals(_checkedDetails, Fingerprint, StringComparison.Ordinal))
        {
            State = State == DryRunState.Passed ? DryRunState.Changed : DryRunState.NotChecked;
            CheckMessage = null;
        }
        else if (State == DryRunState.NotChecked)
        {
            // Why a check stopped before its dry run was about the choices as they were.
            CheckMessage = null;
        }

        OnPropertyChanged(nameof(Requests));
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(ShownSubject));
        OnPropertyChanged(nameof(Warning));
        OnPropertyChanged(nameof(IsDestructive));
        OnPropertyChanged(nameof(ConfirmsOnEnter));
        OnPropertyChanged(nameof(RequiredName));
        OnPropertyChanged(nameof(RequiredNameWhy));
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(ReadyText));
        CheckCommand.NotifyCanExecuteChanged();
    }

    private async Task CheckAsync()
    {
        if (!HasDryRun || Problem is not null)
        {
            return;
        }

        var check = ++_checks;
        State = DryRunState.Checking;
        CheckMessage = null;
        CheckCommand.NotifyCanExecuteChanged();
        string? stopped = null;
        try
        {
            await PrepareDryRunAsync(CancellationToken.None);
        }
        catch (ActionNotSentException ex)
        {
            stopped = ex.Message;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            stopped = $"The check failed unexpectedly ({ex.GetType().Name}) before the dry run; nothing was sent.";
        }

        if (stopped is not null || Problem is not null)
        {
            // No dry run was sent, so none was refused: the line beside the buttons says what is missing.
            _checkedDetails = null;
            State = DryRunState.NotChecked;
            CheckMessage = stopped;
            OnPropertyChanged(nameof(IsReady));
            OnPropertyChanged(nameof(ReadyText));
            CheckCommand.NotifyCanExecuteChanged();
            return;
        }

        var details = Fingerprint;
        DryRunState state;
        string message;
        var notAnswered = false;
        try
        {
            await DryRunAsync(CancellationToken.None);
            state = DryRunState.Passed;
            message = PassedMessage;
        }
        catch (AdoApiException ex)
        {
            state = DryRunState.Refused;

            // A server error or a timeout says nothing about the choices.
            var noAnswer = ex.Kind == AdoErrorKind.Network || ex.StatusCode is System.Net.HttpStatusCode.RequestTimeout or >= System.Net.HttpStatusCode.InternalServerError;
            message = ex.NothingWasSent ? ex.Message : $"{(noAnswer ? UnansweredMessage : RefusedMessage)} {ex.Message}";
            notAnswered = ex.NothingWasSent || noAnswer;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            state = DryRunState.Refused;
            message = $"The dry run failed unexpectedly ({ex.GetType().Name}); nothing else was sent.";
        }

        if (check != _checks)
        {
            return;
        }

        _checkedDetails = details;
        _wasNotAnswered = notAnswered;
        CheckMessage = message;

        // A choice changed while it ran: the answer was for another request.
        State = string.Equals(details, Fingerprint, StringComparison.Ordinal) ? state
            : state == DryRunState.Passed ? DryRunState.Changed : DryRunState.NotChecked;
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(ReadyText));
        CheckCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Completes when no dry run is running, nor any read the form shows (screenshots and tests wait for it).</summary>
    public virtual Task WhenCheckedAsync() => CheckCommand.ExecutionTask ?? Task.CompletedTask;
}

/// <summary>A button on the result toast that follows up on what was sent: <c>Open run 9150 beside</c>.</summary>
/// <param name="Label">The button's text.</param>
/// <param name="Run">What it does.</param>
public sealed record ActionFollowUp(string Label, Action Run)
{
    /// <summary>It undoes a direct action (sends the opposite through the pipeline): the palette offers it as "Undo: …".</summary>
    public bool IsUndo { get; init; }

    /// <summary>An undo's action as its notice said it ("Liked Ivo Sample's comment (!4821)."): the palette's "Undo: …".</summary>
    public string? Done { get; init; }

    /// <summary>Set on an Undo that later notices keep (<see cref="KeptUndos"/>).</summary>
    public KeptUndo? Kept { get; init; }
}
