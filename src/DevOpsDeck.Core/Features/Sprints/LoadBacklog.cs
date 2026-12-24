using System.Globalization;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// What one refresh of the Backlog view reads: the team's iterations and backlog settings, the requirement-level items
/// (stories) of the backlog and of the current and coming sprints that are not completed or removed, in backlog order,
/// their children, and the states of their types. Cached as JSON (<see cref="BacklogJsonContext"/>).
/// </summary>
/// <param name="Sprints">Every team iteration.</param>
/// <param name="Backlog">The team's backlog settings (levels, order field, backlog iteration, state categories).</param>
/// <param name="Stories">The stories, in backlog order (the order field, then id).</param>
/// <param name="Children">The stories' children (tasks and bugs), every one read unless <paramref name="ChildrenMayHaveMore"/>.</param>
/// <param name="States">The states and colours of every type read.</param>
/// <param name="MayHaveMore">The stories stopped at <see cref="LoadBacklog.MaxStories"/>: more may exist.</param>
/// <param name="Parents">The parents of the stories and children that are not themselves listed (null in a cache older than this field).</param>
/// <param name="ChildrenMayHaveMore">The children stopped at <see cref="LoadBacklog.MaxChildren"/>: a story's may be missing.</param>
/// <param name="Level">
/// The portfolio level listed instead of the requirement level (<see cref="LoadBacklog.RunLevelAsync"/>): the stories are then
/// its items, without children, and <paramref name="Backlog"/> is the settings as it sees them (<see cref="TeamBacklog.At"/>).
/// </param>
/// <param name="Finished">Its completed and removed items, those changed last first; null when they were not asked for.</param>
/// <param name="FinishedMayHaveMore">The finished items stopped at <see cref="LoadBacklog.MaxFinished"/>.</param>
public sealed record BacklogList(
    IReadOnlyList<Sprint> Sprints,
    TeamBacklog Backlog,
    IReadOnlyList<WorkItemSnapshot> Stories,
    IReadOnlyList<WorkItemSnapshot> Children,
    IReadOnlyList<WorkItemTypeStates> States,
    bool MayHaveMore = false,
    bool ChildrenMayHaveMore = false,
    IReadOnlyList<WorkItemSnapshot>? Parents = null,
    BacklogLevel? Level = null,
    IReadOnlyList<WorkItemSnapshot>? Finished = null,
    bool FinishedMayHaveMore = false)
{
    /// <summary>The parents of the stories (and children) that the backlog does not list, read for their names, types and colours.</summary>
    [JsonIgnore]
    public IReadOnlyList<WorkItemSnapshot> ParentItems => Parents ?? [];

    /// <summary>As a <see cref="WorkItemList"/> (stories and children as items), for the rows' states, colours and parents.</summary>
    [JsonIgnore]
    public WorkItemList AsWorkItems => new(Sprints, [.. Stories, .. Finished ?? [], .. Children], ParentItems, States);
}

/// <summary>
/// The reads behind the Backlog view: iterations, the team's settings and backlog configuration, its area paths, one
/// WIQL for the stories in backlog order, their batches, one WIQL for their children, the children's batches, then the
/// states of any type not cached. Requirement and task types, the order field, the backlog iteration and the completed
/// and removed states come from the team's own configuration, never from a list in the app.
/// </summary>
public static class LoadBacklog
{
    /// <summary>The most stories one refresh reads (2 batch calls); the WIQL asks for one more, so a full answer says more exist.</summary>
    public const int MaxStories = 400;

    /// <summary>The most children one refresh reads (5 batch calls); the WIQL asks for one more.</summary>
    public const int MaxChildren = 1000;

    /// <summary>The most finished items of a portfolio level one refresh reads (1 batch call); the WIQL asks for one more.</summary>
    public const int MaxFinished = 200;

    /// <summary>The snapshot key of the Backlog view's list, of portfolio level <paramref name="levelId"/> or the requirement level.</summary>
    public static string SourceKey(ActiveConnection connection, string? levelId = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var key = $"work/backlog/{connection.ProjectId:N}/{connection.TeamId:N}";
        return levelId is null ? key : $"{key}/{levelId}";
    }

    /// <summary>
    /// The WIQL for the stories: the requirement level's types, equal to or under the backlog iteration (the documented
    /// rule for what a team's backlog holds), in none of <paramref name="pastPaths"/> (sprints that are over), in no
    /// completed or removed state, in the team's areas, ordered by the backlog's order field (lower first), then id.
    /// With <paramref name="onlyPath"/>, exactly that iteration instead of everything under the backlog's.
    /// </summary>
    public static string StoriesWiql(TeamBacklog backlog, IReadOnlyList<string> pastPaths, string areaClause, IReadOnlyList<WorkItemTypeStates>? typeStates = null, string? onlyPath = null)
    {
        ArgumentNullException.ThrowIfNull(backlog);
        ArgumentNullException.ThrowIfNull(pastPaths);
        ArgumentNullException.ThrowIfNull(areaClause);
        var text = new System.Text.StringBuilder(OnLevel(backlog, onlyPath));
        if (pastPaths.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" AND [System.IterationPath] NOT IN ({string.Join(", ", pastPaths.Select(WorkItemsClient.WiqlLiteral))})");
        }

        var closed = backlog.ClosedStates(backlog.RequirementTypes, typeStates);
        if (closed.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" AND [System.State] NOT IN ({string.Join(", ", closed.Select(WorkItemsClient.WiqlLiteral))})");
        }

        text.Append(areaClause);
        var order = LoadWorkItems.IsPlainReferenceName(backlog.OrderField) ? $"[{backlog.OrderField}] ASC, " : string.Empty;
        text.Append(CultureInfo.InvariantCulture, $" ORDER BY {order}[System.Id] ASC");
        return text.ToString();
    }

    /// <summary>
    /// The WIQL for a level's completed and removed items (<paramref name="backlog"/> as that level sees it), those changed
    /// last first; null when none of its states is either.
    /// </summary>
    public static string? FinishedWiql(TeamBacklog backlog, string areaClause, IReadOnlyList<WorkItemTypeStates>? typeStates = null)
    {
        ArgumentNullException.ThrowIfNull(backlog);
        return backlog.ClosedStates(backlog.RequirementTypes, typeStates) is { Count: > 0 } closed
            ? $"{OnLevel(backlog, null)} AND [System.State] IN ({string.Join(", ", closed.Select(WorkItemsClient.WiqlLiteral))}){areaClause} ORDER BY [System.ChangedDate] DESC"
            : null;
    }

    // The items of the level's types, under the backlog iteration or in exactly one.
    private static string OnLevel(TeamBacklog backlog, string? onlyPath)
    {
        var types = string.Join(", ", backlog.RequirementTypes.Select(WorkItemsClient.WiqlLiteral));
        var iteration = onlyPath is null
            ? $"UNDER {WorkItemsClient.WiqlLiteral(backlog.BacklogIterationPath)}"
            : $"= {WorkItemsClient.WiqlLiteral(onlyPath)}";
        return $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.WorkItemType] IN ({types}) AND [System.IterationPath] {iteration}";
    }

    /// <summary>
    /// The items of portfolio level <paramref name="levelId"/> that are not finished, in backlog order, whatever iteration
    /// under the backlog's they are in, with their parents (on whichever level those are) but no children; with
    /// <paramref name="withFinished"/> the completed and removed ones too, by a WIQL of their own, so they never take the
    /// place of an open one. A level the team no longer has or shows gives a list without a level.
    /// </summary>
    public static async Task<BacklogList> RunLevelAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        string levelId,
        bool withFinished,
        TeamReads team,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(team);
        var sprints = await team.SprintsAsync(cancellationToken);
        var settings = await team.BacklogAsync(cancellationToken);
        if (settings.At(levelId) is not { } backlog)
        {
            return new BacklogList(sprints, settings, [], [], []);
        }

        var level = settings.Levels!.First(l => string.Equals(l.Id, levelId, StringComparison.OrdinalIgnoreCase));
        var areas = LoadWorkItems.AreaClause(await team.AreasAsync(cancellationToken));
        var me = await connection.GetUserIdAsync(cancellationToken);
        var own = await states.ForAsync(backlog.RequirementTypes, cancellationToken);
        var noChildren = new HashSet<int>();
        var open = await ReadAsync(connection, states, sprints, backlog, StoriesWiql(backlog, [], areas, own), me, noChildren, cancellationToken);
        open = open with { Level = level, States = Together(open.States, own) };
        if (!withFinished)
        {
            return open;
        }

        if (FinishedWiql(backlog, areas, own) is not { } wiql)
        {
            return open with { Finished = [] };
        }

        var finished = await ReadAsync(connection, states, sprints, backlog, wiql, me, noChildren, cancellationToken, MaxFinished);

        // Read last, so it wins: an item finished between the two reads is in both.
        var done = finished.Stories.Select(s => s.Id).ToHashSet();
        return open with
        {
            Stories = [.. open.Stories.Where(s => !done.Contains(s.Id))],
            Finished = finished.Stories,
            FinishedMayHaveMore = finished.MayHaveMore,
            Parents = [.. open.ParentItems.Concat(finished.ParentItems).DistinctBy(p => p.Id)],
            States = Together(open.States, finished.States),
        };

        static IReadOnlyList<WorkItemTypeStates> Together(IReadOnlyList<WorkItemTypeStates> one, IReadOnlyList<WorkItemTypeStates> other) =>
            [.. one.Concat(other).DistinctBy(t => t.Type, StringComparer.OrdinalIgnoreCase)];
    }

    /// <param name="connection">The connection.</param>
    /// <param name="states">The states cache.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <param name="withSprints">With the stories of the current and coming sprints; else only those in no sprint.</param>
    /// <param name="childrenOf">Read the tasks and bugs of these stories only; null reads every story's.</param>
    /// <param name="team">The connection's shared team reads; null (the phone) reads the iterations, settings and areas here.</param>
    public static async Task<BacklogList> RunAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        TimeProvider time,
        CancellationToken cancellationToken,
        bool withSprints = true,
        IReadOnlySet<int>? childrenOf = null,
        TeamReads? team = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(time);
        var sprints = await (team?.SprintsAsync(cancellationToken) ?? LoadSprints.RunAsync(connection, cancellationToken));
        var backlog = await (team?.BacklogAsync(cancellationToken) ?? TeamBacklog.ReadAsync(connection, time, cancellationToken));
        if (backlog.RequirementTypes.Count == 0)
        {
            return new BacklogList(sprints, backlog, [], [], []);
        }

        var areas = await (team?.AreasAsync(cancellationToken) ?? connection.Work.GetTeamFieldValuesAsync(connection.Project, connection.Team, cancellationToken));
        var today = SprintPhaseRules.Today(time);
        var past = sprints
            .Where(s => !withSprints || s.Finish is { } finish && SprintPhaseRules.Day(finish) < today)
            .Select(s => s.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var me = await connection.GetUserIdAsync(cancellationToken);

        // The configuration may leave a state out (a type's Removed), so the types' own states are read too: through the
        // states cache, two requests per type a day.
        var requirementStates = await states.ForAsync(backlog.RequirementTypes, cancellationToken);
        var wiql = StoriesWiql(backlog, past, LoadWorkItems.AreaClause(areas), requirementStates);
        return await ReadAsync(connection, states, sprints, backlog, wiql, me, childrenOf, cancellationToken);
    }

    /// <summary>
    /// The unfinished stories of one sprint that is over, with their tasks and bugs, in backlog order: the Plan view's
    /// finished source, read only when it is chosen. <paramref name="read"/> is what the Backlog view read (the sprints
    /// and the team's settings are not read again).
    /// </summary>
    public static async Task<BacklogList> RunSprintAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        BacklogList read,
        string sprintPath,
        CancellationToken cancellationToken,
        IReadOnlySet<int>? childrenOf = null,
        TeamReads? team = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(sprintPath);
        if (read.Backlog.RequirementTypes.Count == 0)
        {
            return new BacklogList(read.Sprints, read.Backlog, [], [], []);
        }

        var areas = await (team?.AreasAsync(cancellationToken) ?? connection.Work.GetTeamFieldValuesAsync(connection.Project, connection.Team, cancellationToken));
        var me = await connection.GetUserIdAsync(cancellationToken);
        var requirementStates = await states.ForAsync(read.Backlog.RequirementTypes, cancellationToken);
        var wiql = StoriesWiql(read.Backlog, [], LoadWorkItems.AreaClause(areas), requirementStates, sprintPath);
        return await ReadAsync(connection, states, read.Sprints, read.Backlog, wiql, me, childrenOf, cancellationToken);
    }

    /// <summary>The WIQL for the children of <paramref name="storyIds"/>.</summary>
    public static string ChildrenWiql(IReadOnlyCollection<int> storyIds)
    {
        ArgumentNullException.ThrowIfNull(storyIds);
        var ids = string.Join(", ", storyIds.Order().Select(i => i.ToString(CultureInfo.InvariantCulture)));
        var condition = storyIds.Count == 1 ? $"[System.Parent] = {ids}" : $"[System.Parent] IN ({ids})";
        return $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND {condition} ORDER BY [System.Id]";
    }

    // The stories the WIQL names, their tasks and bugs, the parents not listed and the states of every type read.
    private static async Task<BacklogList> ReadAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        IReadOnlyList<Sprint> sprints,
        TeamBacklog backlog,
        string wiql,
        Guid me,
        IReadOnlySet<int>? childrenOf,
        CancellationToken cancellationToken,
        int max = MaxStories)
    {
        // The order field too: the Plan view puts the finished sprint's stories among the open ones by it.
        var orderField = LoadWorkItems.IsPlainReferenceName(backlog.OrderField) ? backlog.OrderField : null;
        var fields = LoadWorkItems.WithOrder(WorkItemEnvironmentFields.BatchFields(connection.Profile), orderField);
        var environments = WorkItemEnvironmentFields.Of(connection.Profile);
        var storyIds = await connection.WorkItems.QueryIdsAsync(connection.Project, wiql, max + 1, cancellationToken);
        var mayHaveMore = storyIds.Count > max;
        storyIds = [.. storyIds.Take(max)];
        var read = storyIds.Count == 0 ? [] : await connection.WorkItems.GetBatchAsync(storyIds, fields, cancellationToken);

        // In the WIQL's order (the batch answers in its own).
        var byId = read.ToDictionary(i => i.Id);
        var stories = await LoadWorkItems.OwnNamesAsync(
            connection, storyIds.Where(byId.ContainsKey).Select(id => LoadWorkItems.Map(byId[id], me, environments, orderField)), cancellationToken);

        var children = new List<WorkItemSnapshot>();
        var childrenMayHaveMore = false;
        List<int> parentsOfChildren = [.. stories.Select(s => s.Id).Where(id => childrenOf?.Contains(id) ?? true)];
        if (parentsOfChildren.Count > 0)
        {
            var childIds = await connection.WorkItems.QueryIdsAsync(
                connection.Project, ChildrenWiql(parentsOfChildren), MaxChildren + 1, cancellationToken);
            childrenMayHaveMore = childIds.Count > MaxChildren;
            var listed = stories.Select(s => s.Id).ToHashSet();

            // An item read once is not read again: a child that is itself listed (a story under a story) is not.
            var toRead = childIds.Take(MaxChildren).Where(id => !listed.Contains(id)).ToList();
            var childItems = toRead.Count == 0 ? [] : await connection.WorkItems.GetBatchAsync(toRead, fields, cancellationToken);
            children.AddRange(await LoadWorkItems.OwnNamesAsync(
                connection, childItems.Where(c => c.Parent is { } parent && listed.Contains(parent)).Select(c => LoadWorkItems.Map(c, me, environments)), cancellationToken));
        }

        // The stories' parents (a Feature) that the backlog does not hold, one batch call, as the Sprints view reads them. One
        // that cannot be read (deleted, no access) is simply absent: its row keeps the bare id.
        var parentIds = MissingParents(stories, children);
        var parents = parentIds.Count == 0
            ? []
            : await LoadWorkItems.OwnNamesAsync(
                connection,
                (await connection.WorkItems.GetBatchAsync(parentIds, fields, cancellationToken)).Select(p => LoadWorkItems.Map(p, me, environments)),
                cancellationToken);

        var typeStates = await states.ForAsync(stories.Concat(children).Concat(parents).Where(i => WorkItemRules.OtherProjectOf(i, connection.Project) is null).Select(i => i.Type), cancellationToken);
        return new BacklogList(sprints, backlog, stories, children, typeStates, mayHaveMore, childrenMayHaveMore, parents);
    }

    /// <summary>The parent ids of <paramref name="stories"/> and <paramref name="children"/> that none of them is (what is not read yet).</summary>
    public static IReadOnlyList<int> MissingParents(IReadOnlyList<WorkItemSnapshot> stories, IReadOnlyList<WorkItemSnapshot> children)
    {
        ArgumentNullException.ThrowIfNull(stories);
        ArgumentNullException.ThrowIfNull(children);
        var held = stories.Concat(children).Select(i => i.Id).ToHashSet();
        return [.. stories.Concat(children).Select(i => i.ParentId).OfType<int>().Where(id => !held.Contains(id)).Distinct()];
    }
}

// Enums as names, as in every cache context.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(BacklogList))]
internal sealed partial class BacklogJsonContext : JsonSerializerContext;
