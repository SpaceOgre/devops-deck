using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What a close of the app has to ask or send first: changes a page holds and has not applied, a plan not sent, a change
/// still waiting to be sent. Its state is about one close and is read nowhere else.
/// </summary>
/// <param name="shell">The window whose page is shown when something is asked about it.</param>
/// <param name="pages">The view models of the pages opened so far.</param>
/// <param name="services">The app's services.</param>
public sealed partial class ExitGuard(MainWindowViewModel shell, Func<IEnumerable<object>> pages, AppServices services) : ObservableObject
{
    // With the wiki texts that the disk did not take: only a close loses those.
    private UnsentDrafts Unsent() => UnsentDrafts.Of([.. services.Drafts, services.WikiDrafts.Unwritten]);

    // A plan or edits not sent: a plan is shown, and they are dropped only if the user says so. A close never sends them.
    private bool AskAboutUnsentDraft(Action exit)
    {
        var drafts = Unsent();
        if (!drafts.Any)
        {
            return false;
        }

        if (drafts.All.FirstOrDefault(d => d.PageKey is not null) is { PageKey: { } page, ShowAction: var show, ProjectId: var of })
        {
            if (services.Connection.Projects.FirstOrDefault(p => p.ProjectId == of) is { } project)
            {
                shell.NavigateTo(page, project);
            }
            else
            {
                shell.NavigateTo(page);
            }

            if (show is not null)
            {
                (shell.CurrentPage as IActionPage)?.StartAction(show);
            }
        }

        _ = services.Actions.RunAsync(ActionRequest.ForLocalChoice(
            $"Exit without sending your {drafts.Noun}?",
            $"The {drafts.Noun} {drafts.Is} not saved anywhere: exiting discards {drafts.It}. Cancel keeps {drafts.It}, so you can review and send {drafts.It}. Nothing is sent to Azure DevOps.",
            $"{drafts.Unsent}.",
            "Discard and exit",
            _ =>
            {
                drafts.Discard();
                exit();
                return Task.CompletedTask;
            },
            "Discarding…",
            $"Discarded the {drafts.Noun}.") with
        {
            IsDestructive = true,
            CancelText = drafts.KeepText,
        });
        return true;
    }

    /// <summary>
    /// Before the app exits: when a page holds changes not yet applied (Settings › Team profile's draft), shows them and asks
    /// once, through the confirm dialog, whether to discard them and exit; Cancel keeps them and the app open. Returns true
    /// when it asked (the caller cancels this close; <paramref name="exit"/> closes again after Discard), false when there
    /// is nothing to ask (or the dialog is busy with something else).
    /// </summary>
    public bool AskBeforeExit(Action exit)
    {
        ArgumentNullException.ThrowIfNull(exit);
        services.WikiDrafts.Unwritten.TryAgain();
        var holder = pages().OfType<IHoldsDraft>().FirstOrDefault(p => p.UnappliedChanges is not null);
        var drafts = Unsent();
        // The wait for a send was given up and said: this close quits, whatever is still busy with it.
        if (_givenUp && services.Actions.IsBusy)
        {
            return false;
        }

        if (services.Actions.IsBusy)
        {
            // Something is in the way of the question: the close waits rather than lose what would be asked about.
            if (holder is null && !drafts.Any)
            {
                return false;
            }

            SayFinishFirst();
            return true;
        }

        if (holder is null)
        {
            return AskAboutUnsentDraft(exit);
        }

        var planned = !drafts.Any ? string.Empty : $" Your {drafts.Noun} {drafts.Is} discarded too ({drafts.Unsent}).";
        var changes = holder.UnappliedChanges!;
        shell.NavigateTo(MainWindowViewModel.SettingsPage);
        holder.ShowDraft();
        _ = services.Actions.RunAsync(ActionRequest.ForLocalChoice(
            "Exit without applying your profile changes?",
            "Settings › Team profile has changes that are not applied. Exiting discards them; Cancel keeps them, so you can apply them." + planned + " Nothing is sent to Azure DevOps.",
            $"Not applied: {changes}.",
            "Discard and exit",
            _ =>
            {
                holder.DiscardDraft();
                drafts.Discard();
                exit();
                return Task.CompletedTask;
            },
            "Exiting…",
            "Discarded the profile changes.") with
        {
            IsDestructive = true,
        });
        return true;
    }

    // Said above the dialog until it is gone.
    private void SayFinishFirst()
    {
        var actions = services.Actions;
        ExitNotice = actions.IsConfirming
            ? "Finish the open dialog first, then close again."
            : "DevOpsDeck is sending something: close again when it is done.";

        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!actions.IsBusy)
            {
                actions.PropertyChanged -= OnChanged;
                ExitNotice = null;
            }
        }

        actions.PropertyChanged += OnChanged;
    }

    /// <summary>How long a close waits for a change being sent before it says the result is not known.</summary>
    public static readonly TimeSpan ExitSendLimit = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a close waits for a send of many requests (a plan) to come further. Longer than one request can take with
    /// its retries after a 429 (three waits of 30 s).
    /// </summary>
    public static readonly TimeSpan ExitStallLimit = TimeSpan.FromMinutes(2);

    private bool _exitPending;
    private bool _sendSettled;
    private bool _givenUp;

    /// <summary>What a close that has to wait says, above everything in the window (a dialog too); null otherwise.</summary>
    [ObservableProperty]
    public partial string? ExitNotice { get; private set; }

    /// <summary>
    /// Before the app exits: a page still holding a change it sends by itself (a story's new place, waiting out its pause)
    /// sends it now. Returns true when the close has to be cancelled: <paramref name="exit"/> closes again once everything
    /// was accepted, and a failure leaves the app open with its notice. The wait is bounded (<see cref="ExitSendLimit"/>):
    /// after it the next close goes through at once. A send that says how far it has come (a plan's) is waited for as long as
    /// it comes further (<see cref="ExitStallLimit"/>). Only one such wait runs; a close meanwhile is cancelled.
    /// </summary>
    public bool SendBeforeExit(Action exit)
    {
        ArgumentNullException.ThrowIfNull(exit);
        if (_sendSettled || _givenUp)
        {
            return false;
        }

        if (_exitPending)
        {
            return true;
        }

        var holders = pages().OfType<IHoldsSend>().Where(p => p.HasUnsent).ToList();
        if (holders.Count == 0)
        {
            return false;
        }

        _exitPending = true;
        Exiting = SendThenExitAsync(holders, exit);
        return true;
    }

    /// <summary>
    /// The close that comes is another one than the "Close again" that <see cref="ExitNotice"/> spoke of: it waits for what is
    /// held as the first did.
    /// </summary>
    public void WaitAgain() => _givenUp = false;

    /// <summary>The sending a close started (<see cref="SendBeforeExit"/>), for tests.</summary>
    public Task Exiting { get; private set; } = Task.CompletedTask;

    private async Task SendThenExitAsync(IReadOnlyList<IHoldsSend> holders, Action exit)
    {
        var what = string.Join(" and ", holders.Select(h => h.Unsent));
        var sending = SendAllAsync(holders);
        try
        {
            if (!await WaitForSendAsync(sending, what, holders))
            {
                // Given up: the next close goes through. Should it be accepted or refused after all, a close asks again.
                _givenUp = true;
                what = holders.Select(h => h.InFlight).FirstOrDefault(i => i is not null) ?? what;
                var drafts = Unsent();
                var lost = drafts.Any ? $" What was not sent of your {drafts.Noun} is lost then." : string.Empty;
                ExitNotice = $"It is not known whether {what} was sent. Close again to quit anyway.{lost}";
                _ = ForgetGivenUpAsync(sending);
                return;
            }

            ExitNotice = null;
            if (await sending)
            {
                CloseNow(exit);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A bug in the sending must not keep the app open. By type only, as the pipeline does.
            services.Log.Error("app", $"Sending before exit failed unexpectedly: {ex.GetType().Name}");
            ExitNotice = null;
            CloseNow(exit);
        }
        finally
        {
            _exitPending = false;
        }
    }

    // The close that follows does not send again (it would loop on a send that failed by a bug); a later one does.
    private void CloseNow(Action exit)
    {
        _sendSettled = true;
        try
        {
            exit();
        }
        finally
        {
            _sendSettled = false;
        }
    }

    private static async Task<bool> SendAllAsync(IReadOnlyList<IHoldsSend> holders)
    {
        var sent = true;
        foreach (var holder in holders)
        {
            sent &= await holder.SendNowAsync();
        }

        return sent;
    }

    // False when the limit passed. A dialog that is open is the user's to answer: it is said, and the time does not run.
    // A send that says how far it has come has its time counted from the last change of that: giving up on one that moves
    // would lose what is left of it, and one that stands still (an answer that never ends) must not hold the app open.
    private async Task<bool> WaitForSendAsync(Task sending, string what, IReadOnlyList<IHoldsSend> holders)
    {
        var actions = services.Actions;
        DateTimeOffset? until = null;
        (string Progress, DateTimeOffset Until)? last = null;
        while (!sending.IsCompleted)
        {
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChanged(object? sender, PropertyChangedEventArgs e) => changed.TrySetResult();
            void OnProgressed(object? sender, EventArgs e) => changed.TrySetResult();
            actions.PropertyChanged += OnChanged;
            foreach (var holder in holders)
            {
                holder.ProgressChanged += OnProgressed;
            }

            using var stop = new CancellationTokenSource();
            try
            {
                if (actions.IsConfirming)
                {
                    until = null;
                    last = null;
                    ExitNotice = $"Finish the open dialog first: DevOpsDeck closes after it has sent {what}.";
                    await Task.WhenAny(sending, changed.Task);
                }
                else if (holders.Select(h => h.Progress).FirstOrDefault(p => p is not null) is { } progress)
                {
                    until = null;
                    ExitNotice = $"Sending the plan before closing: {progress}…";
                    if (last?.Progress != progress)
                    {
                        last = (progress, services.Time.GetUtcNow() + ExitStallLimit);
                    }

                    if (await PassedAsync(last.Value.Until, sending, changed.Task, stop.Token))
                    {
                        return sending.IsCompleted;
                    }
                }
                else
                {
                    ExitNotice = $"Sending {what} before closing…";
                    until ??= services.Time.GetUtcNow() + ExitSendLimit;
                    if (await PassedAsync(until.Value, sending, changed.Task, stop.Token))
                    {
                        return sending.IsCompleted;
                    }
                }
            }
            finally
            {
                actions.PropertyChanged -= OnChanged;
                foreach (var holder in holders)
                {
                    holder.ProgressChanged -= OnProgressed;
                }

                await stop.CancelAsync();
            }
        }

        return true;
    }

    // Waits for the send or a change; true when the time ran out first.
    private async Task<bool> PassedAsync(DateTimeOffset until, Task sending, Task changed, CancellationToken stop)
    {
        var left = until - services.Time.GetUtcNow();
        var limit = Task.Delay(left > TimeSpan.Zero ? left : TimeSpan.Zero, services.Time, stop);
        return await Task.WhenAny(sending, changed, limit) == limit;
    }

    private async Task ForgetGivenUpAsync(Task sending)
    {
        try
        {
            await sending;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            services.Log.Error("app", $"Sending before exit failed unexpectedly: {ex.GetType().Name}");
        }

        _givenUp = false;
        ExitNotice = null;
    }
}
