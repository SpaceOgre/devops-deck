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
    // A plan not sent: shown, and dropped only if the user says so. A close never sends it.
    private bool AskAboutUnsentDraft(Action exit)
    {
        if (services.Drafts.FirstOrDefault(d => d.Unsent is not null) is not { } draft)
        {
            return false;
        }

        var unsent = draft.Unsent!;
        shell.NavigateTo(draft.PageKey);
        (shell.CurrentPage as IActionPage)?.StartAction(draft.ShowAction);
        _ = services.Actions.RunAsync(ActionRequest.ForLocalChoice(
            "Exit without sending your plan?",
            "The plan is not saved anywhere: exiting discards it. Cancel keeps it, so you can review and send it. Nothing is sent to Azure DevOps.",
            $"{unsent}.",
            "Discard and exit",
            _ =>
            {
                draft.Discard();
                exit();
                return Task.CompletedTask;
            },
            "Discarding…",
            "Discarded the plan.") with
        {
            IsDestructive = true,
            CancelText = "Keep the plan",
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
        var holder = pages().OfType<IHoldsDraft>().FirstOrDefault(p => p.UnappliedChanges is not null);
        var drafts = services.Drafts.Where(d => d.Unsent is not null).ToList();
        // The wait for a send was given up and said: this close quits, whatever is still busy with it.
        if (_givenUp && services.Actions.IsBusy)
        {
            return false;
        }

        if (services.Actions.IsBusy)
        {
            // Something is in the way of the question: the close waits rather than lose what would be asked about.
            if (holder is null && drafts.Count == 0)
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

        var planned = drafts.Count == 0 ? string.Empty : $" Your plan is discarded too ({drafts[0].Unsent}).";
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
                drafts.ForEach(d => d.Discard());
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
                var lost = services.Drafts.Any(d => d.Unsent is not null) ? " What was not sent of your plan is lost then." : string.Empty;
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
