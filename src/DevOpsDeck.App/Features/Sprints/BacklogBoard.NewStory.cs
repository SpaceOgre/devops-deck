using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// New user story from the Backlog view (<see cref="NewStory"/>): starting it, keeping what was typed when the form is
/// closed without creating (in memory only), and selecting the story once it exists.
/// </summary>
public sealed partial class BacklogBoard
{
    private StoryDraft? _draft;
    private string? _draftWarning;
    private CancellationTokenSource? _preparingStory;
    private (int Id, long After)? _created;
    private NewStoryForm? _openStory;
    private bool _keeping;

    /// <summary>While the form's choices are read: the line above the list; else null.</summary>
    [ObservableProperty]
    public partial string? NewStoryPreparing { get; private set; }

    /// <summary>Whether a story can be created now.</summary>
    public bool CanCreateStory => StoryAvailability.CanRun;

    /// <summary>The button's text, by the team's own type: <c>New user story</c>.</summary>
    public string NewStoryText => Lists?.Value is { } list && NewStoryRules.TypeOf(list.Backlog) is { } type
        ? $"New {type.ToLowerInvariant()}"
        : "New item";

    /// <summary>Why the button is off, else what it does.</summary>
    public string NewStoryTip => StoryAvailability.Reason ?? $"{NewStoryText} (C)";

    /// <summary>
    /// Whether a story can be created: from a list read on this connection, never from the cached one, whose ends, sprints
    /// and types may be days old.
    /// </summary>
    public ActionAvailability StoryAvailability =>
        NewStory.Check(Lists is { Marks.Applied: > 0, Value: { } list } && list.Level?.Id == LevelId ? list : null);

    /// <summary>What was typed in a form closed without creating, or null.</summary>
    public StoryDraft? KeptDraft => _draft;

    /// <summary>Completes when a started form has opened (or could not): what a screenshot and the tests wait for.</summary>
    public Task StoryPrepared { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Opens the New user story dialog (the button, C, the palette, <c>--action new-story</c>), reading its choices first.
    /// Completes when the dialog is closed.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task CreateStory()
    {
        if (NewStoryPreparing is not null)
        {
            return;
        }

        // A move still waiting is sent first: the form places a new story against the order it leaves.
        if (HasUnsentMove)
        {
            await FlushMovesAsync();
            if (NewStoryPreparing is not null)
            {
                return;
            }
        }

        var preparing = PrepareStoryAsync();
        StoryPrepared = preparing;
        if (await preparing is not { } form)
        {
            return;
        }

        var actions = _services.Actions;
        _openStory = form;
        ActionOutcome outcome;
        try
        {
            outcome = await actions.RunAsync(NewStory.Request(form, ReadAgain).On(Connection));
        }
        finally
        {
            _openStory = null;
        }

        if (outcome == ActionOutcome.Sent || form.CreatedId is not null)
        {
            return;
        }

        _draft = form.Draft.HasText ? form.Draft : null;
        if (_draft is null)
        {
            // Emptied and closed: the way out of a warning about an earlier attempt.
            _draftWarning = null;
        }

        if (_draft is not null && outcome == ActionOutcome.Cancelled)
        {
            actions.ReportSuccess("What you typed for the new item is kept until the app closes.", new ActionFollowUp("Discard", Discard));
        }
    }

    // Reads the form's choices; null when it cannot open (said in the notice) or the view was left.
    private async Task<NewStoryForm?> PrepareStoryAsync()
    {
        var actions = _services.Actions;
        if (StoryAvailability is { CanRun: false, Reason: var reason })
        {
            actions.ReportFailure(reason ?? NewStory.NotReadReason);
            return null;
        }

        if (actions.IsBusy)
        {
            actions.ReportBusy();
            return null;
        }

        var list = WithMoves(Lists!.Value!);
        var stop = _preparingStory = new CancellationTokenSource();
        NewStoryPreparing = $"Reading the team's areas and parents for a {NewStoryText.ToLowerInvariant()}…";
        NewStoryContext context;
        try
        {
            context = await NewStory.ReadAsync(
                Connection, list, WorkItemStatesCache.For(Connection, _sync.Store, _time), _time, stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is AdoApiException or ActionFailedException)
        {
            actions.ReportFailure($"Could not open {NewStoryText.ToLowerInvariant()}. {ex.Message}");
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Not from Azure DevOps (a bug): by type only, as the pipeline does.
            LogNewStory(ex);
            actions.ReportFailure($"Could not open {NewStoryText.ToLowerInvariant()}. It failed unexpectedly ({ex.GetType().Name}).");
            return null;
        }
        finally
        {
            NewStoryPreparing = null;
        }

        if (stop.IsCancellationRequested)
        {
            return null;
        }

        if (actions.IsBusy)
        {
            actions.ReportBusy();
            return null;
        }

        try
        {
            return OpenForm(context);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogNewStory(ex);
            actions.ReportFailure($"Could not open {NewStoryText.ToLowerInvariant()}. It failed unexpectedly ({ex.GetType().Name}).");
            return null;
        }
    }

    // Leaving the view stops a read under way: no dialog opens late.
    private void StopNewStory() => _preparingStory?.Cancel();

    private void OnNewStoryChanged()
    {
        OnPropertyChanged(nameof(CanCreateStory));
        OnPropertyChanged(nameof(NewStoryText));
        OnPropertyChanged(nameof(NewStoryTip));
    }

    private NewStoryForm OpenForm(NewStoryContext context)
    {
        NewStoryForm form = null!;
        form = new NewStoryForm(context, _draft, _draftWarning, WorkItemSuggestions.OfNewItem(context.Connection, _sync.Store, _time, _services.Log))
        {
            Success = item => Notice(context, form, item),
            Created = item => OnCreated(context, form, item),
            AfterFailed = LogNewStory,
            MayExist = warning =>
            {
                _draftWarning = $"{warning} Empty the fields and close to drop this warning.";
                ReadAgain();
            },
        };
        return form;
    }

    private void LogNewStory(Exception ex) =>
        _services.Log.Error("action", $"{NewStory.RequestName}: failed unexpectedly: {ex.GetType().Name}");

    private void Discard()
    {
        _draft = null;
        _draftWarning = null;
        _services.Actions.ReportSuccess("Discarded.");
    }

    // The draft is done with: open the group the story lands in, and select it once a read shows it.
    private void OnCreated(NewStoryContext context, NewStoryForm form, WorkItem item)
    {
        _draft = null;
        _draftWarning = null;
        var path = form.Where?.Path ?? context.Backlog.BacklogIterationPath;
        var sprint = TeamSprints.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
        _expanded[sprint is null ? BacklogRules.BacklogKey : BacklogRules.KeyOf(sprint)] = true;
        _created = (item.Id, Lists?.Marks.Started ?? 0);
        ReadAgain();
    }

    private string Notice(NewStoryContext context, NewStoryForm form, WorkItem item)
    {
        var where = form.Where is { IsBacklog: false } sprint ? $"in {sprint.Display}" : context.Level is { } level ? $"in {level.Name}" : "on the backlog";
        var snapshot = LoadWorkItems.Map(item, Connection.UserId ?? Guid.Empty);
        var filter = SprintFilter.None with { Text = string.IsNullOrWhiteSpace(Text) ? null : Text };
        var hidden = !SprintFilterRules.Matches(filter, SprintsScope.Everyone, snapshot) ? " The filter hides it."
            : !SprintFilterRules.Matches(filter, Scope, snapshot) ? " Mine hides it: it is not assigned to you."
            : string.Empty;
        return $"Created {context.Type} {item.Id.ToString(CultureInfo.InvariantCulture)} {where}.{hidden}";
    }

    // A selection the user makes (a click, j/k, a link) ends the wait for the new story; the list keeping its own does not.
    private void OnUserSelected(object? sender, EventArgs e)
    {
        if (!_keeping)
        {
            _created = null;
        }
    }

    // After the rows were applied: selects the story just created once it shows; a read started after the create that does
    // not show it (filtered, or gone) ends the wait.
    private void SelectCreated()
    {
        if (_created is not { } created)
        {
            return;
        }

        if (VisibleRows().FirstOrDefault(r => r.Id == created.Id) is { } row)
        {
            _created = null;
            Detail.Selection.SelectRow(row);
        }
        else if (Lists is { } lists && lists.Marks.Applied > created.After)
        {
            _created = null;
        }
    }
}
