using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// A new item of the level the Backlog view shows (New user story, New idea): what is read when its form opens and the request it becomes. Opening reads the
/// team's iterations, areas and backlog settings now, never what the lists keep of them (<see cref="TeamReads"/>), then the
/// type's fields and the open items of the level above (nothing is read per keystroke, and
/// nothing is sent before Create). Always confirmed, never direct: the app cannot take a create back.
/// </summary>
public static class NewStory
{
    /// <summary><c>--action new-story</c>.</summary>
    public const string ActionName = "new-story";

    /// <summary>The name the log gives the create: it holds nothing the user typed.</summary>
    public const string RequestName = "create-story";

    public const string NotReadReason = "The team's backlog settings are not read yet.";

    public const string NoLevelReason = "The team's backlog configuration has no requirement level.";

    /// <summary>The level was removed or hidden since the list was read.</summary>
    public const string LevelGoneReason = "The team's backlog configuration no longer has this level.";

    /// <summary>Whether a story can be created from what the Backlog view has read.</summary>
    public static ActionAvailability Check(BacklogList? list) =>
        list is null ? ActionAvailability.Unavailable(NotReadReason)
        : NewStoryRules.TypeOf(list.Backlog) is null ? ActionAvailability.Unavailable(NoLevelReason)
        : ActionAvailability.Available;

    /// <summary>
    /// Reads what the form offers. Throws <see cref="AdoApiException"/>, or <see cref="ActionFailedException"/> when the
    /// team has no default area; a failed read of the parents or the type's fields only narrows the form and says why.
    /// </summary>
    public static async Task<NewStoryContext> ReadAsync(
        ActiveConnection connection,
        BacklogList list,
        WorkItemStatesCache states,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(states);
        var team = TeamReads.For(connection, time);
        var readingSprints = team.ReadSprintsAsync(cancellationToken);
        var readingAreas = team.ReadAreasAsync(cancellationToken);
        var readingBacklog = team.ReadBacklogAsync(cancellationToken);
        await Task.WhenAll(readingSprints, readingAreas, readingBacklog);
        var (areas, backlog) = (await readingAreas, await readingBacklog);
        if (list.Level is { } level)
        {
            backlog = backlog.At(level.Id) ?? throw new ActionFailedException(LevelGoneReason);
        }

        list = list with { Sprints = await readingSprints, Backlog = backlog };
        var type = NewStoryRules.TypeOf(backlog) ?? throw new ActionFailedException(NoLevelReason);
        var areaPath = !string.IsNullOrWhiteSpace(areas.DefaultValue) ? areas.DefaultValue
            : areas.Values?.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.Value))?.Value
            ?? throw new ActionFailedException("The team has no default area path, so a new item would have no area of the team's.");
        var areaField = LoadWorkItems.IsPlainReferenceName(areas.Field?.ReferenceName) ? areas.Field!.ReferenceName! : "System.AreaPath";

        var hasDescription = true;
        var hasAcceptance = false;
        string? acceptanceNote = null;
        try
        {
            var fields = await connection.WorkItems.ListTypeFieldsAsync(connection.Project, type, cancellationToken);
            bool Has(string field) => fields.Any(f => string.Equals(f.ReferenceName, field, StringComparison.OrdinalIgnoreCase));
            hasDescription = Has(NewStoryRules.DescriptionField);
            hasAcceptance = Has(NewStoryRules.AcceptanceCriteriaField);
        }
        catch (AdoApiException ex)
        {
            acceptanceNote = $"Acceptance criteria are not offered: the fields of {type} could not be read. {ex.Message}";
        }

        var (parents, parentNote) = await ReadParentsAsync(connection, backlog, areas, states, cancellationToken);
        string? me = null;
        try
        {
            me = (await connection.GetSignedInUserAsync(cancellationToken)).UniqueName;
        }
        catch (AdoApiException)
        {
            // Me is then not offered; the others still are.
        }

        var today = SprintPhaseRules.Today(time);
        return new NewStoryContext(
            connection,
            backlog,
            type,
            areaField,
            areaPath,
            hasAcceptance,
            acceptanceNote,
            parents,
            parentNote,
            NewStoryRules.People(me, list.Stories.Concat(list.Children).Concat(list.ParentItems)),
            list.Level is null ? NewStoryRules.WhereChoices(backlog, list.Sprints, today) : NewStoryRules.WhereChoices(backlog, [], today),
            NewStoryRules.Ends(list),
            list.Level,
            hasDescription);
    }

    /// <summary>The create as an action: the dialog draws <paramref name="form"/> and confirms what it sends.</summary>
    public static ActionRequest Request(NewStoryForm form, Action refresh)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(refresh);
        return ActionRequest.ForForm($"New {form.Type.ToLowerInvariant()}", string.Empty, form, "Create") with
        {
            Name = RequestName,
            SendingMessage = "Creating…",
            Refresh = refresh,
        };
    }

    /// <summary>
    /// None, then the open items of the types <paramref name="backlog"/> names as parents, in this project only; the note says
    /// what is not offered.
    /// </summary>
    public static async Task<(IReadOnlyList<StoryParent> Parents, string? Note)> ReadParentsAsync(
        ActiveConnection connection,
        TeamBacklog backlog,
        AzureDevOps.Dtos.TeamFieldValues areas,
        WorkItemStatesCache states,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(backlog);
        ArgumentNullException.ThrowIfNull(states);
        if (backlog.ParentTypes is not { Count: > 0 } types)
        {
            return ([StoryParent.None], null);
        }

        try
        {
            var typeStates = await states.ForAsync(types, cancellationToken);
            var wiql = NewStoryRules.ParentsWiql(backlog, LoadWorkItems.AreaClause(areas), typeStates)!;
            var ids = await connection.WorkItems.QueryIdsAsync(connection.Project, wiql, NewStoryRules.MaxParents + 1, cancellationToken);
            var kept = ids.Take(NewStoryRules.MaxParents).ToList();
            var items = kept.Count == 0
                ? []
                : await connection.WorkItems.GetBatchAsync(kept, WorkItemEnvironmentFields.BatchFields(connection.Profile), cancellationToken);

            // The new story is linked to it, which changes the parent too: only one known to be in this project is offered.
            var byId = new Dictionary<int, WorkItemSnapshot>();
            foreach (var item in items)
            {
                if (await connection.WorkItems.IsOwnProjectAsync(item.TeamProject, cancellationToken))
                {
                    byId[item.Id] = LoadWorkItems.Map(item, Guid.Empty);
                }
            }

            List<StoryParent> parents =
                [StoryParent.None, .. kept.Where(byId.ContainsKey).Select(id => new StoryParent(id, byId[id].Type, byId[id].Title))];
            return (parents, ids.Count > NewStoryRules.MaxParents
                ? $"The {NewStoryRules.MaxParents} changed last are offered; more are open."
                : null);
        }
        catch (AdoApiException ex)
        {
            return ([StoryParent.None], $"Parents could not be read, so only None is offered. {ex.Message}");
        }
    }
}
