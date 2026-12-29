using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Edit from a work item's pane: reads the item, opens the form, opens it again when someone else's change came first, and
/// keeps what was typed when it is closed without saving.
/// </summary>
public sealed partial class WorkItemEditing(WorkItemDetailViewModel pane, IWorkItemDetailHost lists, ActionPipeline actions, IUrlLauncher launcher) : ObservableObject
{
    private Action? _stopReading;
    private TaskCompletionSource _prepared = Done();

    /// <summary>While the item is read for the form: the line under the buttons; else null.</summary>
    [ObservableProperty]
    public partial string? Preparing { get; private set; }

    partial void OnPreparingChanged(string? value) => pane.Top?.Refresh();

    /// <summary>Completes once a started form is open (or could not be opened): never waits for the user's answer.</summary>
    public Task Prepared => _prepared.Task;

    /// <summary>Whether the pane has what the form reads with.</summary>
    public ActionAvailability Check() =>
        pane.Services?.Edits is null ? ActionAvailability.Unavailable("A work item cannot be edited here.") : ActionAvailability.Available;

    /// <summary>Another item was chosen: a form still being read does not open.</summary>
    public void Stop() => _stopReading?.Invoke();

    /// <summary>
    /// Opens the form for <paramref name="row"/>'s item and completes once it is closed. Always null: it opens its own dialog,
    /// again when someone else's change came first.
    /// </summary>
    public async Task<ActionRequest?> RunAsync(WorkItemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (pane.Services is not { Edits: { } edits } services || row.Snapshot is not { } item)
        {
            return null;
        }

        // The connection of now: the item, its text and the save stay with it.
        var connection = lists.Connection;
        var prepared = _prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EditWorkItemForm? form;
        try
        {
            form = await OpenAsync(row, item, services, edits);
        }
        catch
        {
            prepared.SetResult();
            throw;
        }

        if (form is null)
        {
            prepared.SetResult();
            return null;
        }

        edits.Opened(connection, form);
        try
        {
            ActionOutcome outcome;
            do
            {
                var running = actions.RunAsync(EditWorkItem.Request(form, lists.RefreshNow).On(connection));
                prepared.TrySetResult();
                outcome = await running;

                // The save lost against someone else's change: the form comes back with the text and what they changed.
                form.Back();
            }
            while (outcome == ActionOutcome.NotSent && form.HasConflict && ReferenceEquals(lists.Connection, connection) && !actions.IsBusy);

            if (outcome == ActionOutcome.Sent || !form.HasChanges)
            {
                edits.Drop(connection, form.Id);
                return null;
            }

            var lost = edits.Keep(connection, form.Id, form.Kept) is { Count: > 0 } names
                ? $" The images added to {WordText.Join(names)} before are not kept any more, to save memory; the text is." : string.Empty;
            if (outcome == ActionOutcome.Cancelled)
            {
                actions.ReportSuccess($"Your changes to {form.Name} are not saved. They are kept until the app closes: Edit opens them again.{lost}", new ActionFollowUp("Discard", () =>
                {
                    edits.Drop(connection, form.Id);
                    actions.ReportSuccess("Discarded.");
                }));
            }
            else if (lost.Length > 0)
            {
                actions.ReportFailure($"{actions.LastResult?.Message}{lost}");
            }

            return null;
        }
        finally
        {
            edits.Closed();
        }
    }

    // The form, or null when it cannot open (said in the notice) or another item was chosen meanwhile.
    private async Task<EditWorkItemForm?> OpenAsync(WorkItemRowViewModel row, WorkItemSnapshot item, WorkItemPaneServices services, WorkItemEditStore edits)
    {
        var connection = lists.Connection;
        using var stop = new CancellationTokenSource();
        _stopReading = stop.Cancel;
        Preparing = $"Reading {item.Name}…";
        try
        {
            // A place in the backlog still waiting to be sent goes first: it gives the item a new revision.
            await lists.BeforeMoveAsync();
            var known = RunningWorkItems.Of(connection).SelectMany(r => r.List.Items.Concat(r.List.Parents)).Append(item).ToList();
            var context = await EditWorkItem.ReadAsync(
                connection, item.Id, WorkItemStatesCache.For(connection, services.Store, services.Time), services.Time, known, stop.Token);
            if (stop.IsCancellationRequested || !ReferenceEquals(pane.Selected, row) || !ReferenceEquals(lists.Connection, connection))
            {
                return null;
            }

            if (actions.IsBusy)
            {
                actions.ReportBusy();
                return null;
            }

            // What an earlier form was closed with, unless the item has it all by now (a save whose answer was lost).
            var kept = edits.Find(connection, item.Id);
            if (kept is not null && kept.Changes.Against(context.Item).Count == 0)
            {
                edits.Drop(connection, item.Id);
                kept = null;
            }

            return new EditWorkItemForm(
                context, new TagEditor(actions, () => connection), pane.SeenTags, launcher.OpenAsync, kept,
                new TextWriting(WorkItemSuggestions.For(row, connection, services, actions.Log), (pane.Mentions as WorkItemMentions)?.PeopleOnly))
            {
                Saved = saved => ShowSaved(row, saved),
                Images = { Pick = actions.Imaging.Pick, GoesOn = () => ReferenceEquals(lists.Connection, connection) },
            };
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is AdoApiException or ActionFailedException)
        {
            actions.ReportFailure($"Could not open {item.Name} for editing. {ex.Message}");
            return null;
        }
        finally
        {
            _stopReading = null;
            Preparing = null;
        }
    }

    // The pane shows what the save answered at once, and the list's next read, which brings the same revision, starts no read
    // of the pane. An answer without the links or text formats is not used: that read then brings them.
    private void ShowSaved(WorkItemRowViewModel row, WorkItem saved)
    {
        if (row.Id != saved.Id || saved.Rev < 1 || saved.Fields is null || row.PaneData is not { Details: { } before } previous
            || saved.MultilineFieldsFormat is null || (saved.Relations is null && (before.ChildIds.Count > 0 || row.Snapshot?.ParentId is not null)))
        {
            return;
        }

        var after = row.PaneData = previous.After(saved.Rev, LoadWorkItemDetails.Map(saved));
        pane.ShowPaneData(row, keepCursor: true);
        pane.Mentioned.Start(row, after);
    }

    private static TaskCompletionSource Done()
    {
        var done = new TaskCompletionSource();
        done.SetResult();
        return done;
    }
}
