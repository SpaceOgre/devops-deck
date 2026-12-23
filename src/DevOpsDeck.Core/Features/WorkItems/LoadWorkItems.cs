using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The queries behind the work item lists: the team's iterations, then my work items in the relevant sprints (one WIQL
/// call; <see cref="RunTeamAsync"/>: the team's, in its area paths, capped at <see cref="MaxTeamItems"/>), read in
/// batches of 200, then their parents not already read (so items group by story), then the states of any type not
/// cached. Maps the DTOs to the slice's own shapes.
/// </summary>
public static class LoadWorkItems
{
    /// <summary>
    /// The most of the team's work items one refresh reads (3 batch calls): the WIQL asks for one more, so a full answer
    /// says more exist (<see cref="WorkItemList.MayHaveMore"/>).
    /// </summary>
    public const int MaxTeamItems = 500;

    /// <summary>
    /// The fields read for each work item; with a profile that names environment fields, a batch also asks for those
    /// (<see cref="WorkItemEnvironmentFields.BatchFields"/>: no request of their own).
    /// </summary>
    public static readonly IReadOnlyList<string> Fields =
    [
        "System.Id",
        WorkItem.TypeField,
        WorkItem.TitleField,
        WorkItem.StateField,
        WorkItem.AssignedToField,
        WorkItem.IterationPathField,
        WorkItem.ParentField,
        WorkItem.ChangedDateField,
        WorkItem.DescriptionField,
        WorkItem.ChangedByField,
        WorkItem.TeamProjectField,
    ];

    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"wit/my-work-items/{connection.ProjectId:N}/{connection.TeamId:N}";
    }

    /// <summary>The snapshot key of the team's work items (the Sprints page).</summary>
    public static string TeamSourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"wit/team-work-items/{connection.ProjectId:N}/{connection.TeamId:N}";
    }

    /// <summary>
    /// The WIQL for the team's work items in <paramref name="iterationPaths"/>, ordered by id: anyone's, in the team's
    /// area paths (<paramref name="areas"/>: each <c>UNDER</c> when it includes the areas below it, else <c>=</c>). With no
    /// area path, or a team field whose name is not a plain reference name, the iteration paths alone decide.
    /// </summary>
    public static string TeamWiql(IReadOnlyList<string> iterationPaths, TeamFieldValues? areas)
    {
        ArgumentNullException.ThrowIfNull(iterationPaths);
        var paths = string.Join(", ", iterationPaths.Select(WorkItemsClient.WiqlLiteral));
        return $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.IterationPath] IN ({paths}){AreaClause(areas)} ORDER BY [System.Id]";
    }

    /// <summary>
    /// The WIQL condition that keeps the team's area paths (<c> AND ([System.AreaPath] UNDER '…' OR …)</c>), or empty when
    /// the team has none or its field's name is not a plain reference name. The Backlog view uses it too.
    /// </summary>
    public static string AreaClause(TeamFieldValues? areas)
    {
        var field = areas?.Field?.ReferenceName ?? "System.AreaPath";
        var values = areas?.Values?.Where(v => !string.IsNullOrWhiteSpace(v.Value)).ToList() ?? [];
        return values.Count > 0 && IsReferenceName(field)
            ? " AND (" + string.Join(" OR ", values.Select(v => $"[{field}] {(v.IncludeChildren ? "UNDER" : "=")} {WorkItemsClient.WiqlLiteral(v.Value)}")) + ")"
            : string.Empty;
    }

    /// <summary>Whether <paramref name="field"/> may go into a WIQL in brackets: only letters, digits, dots and underscores.</summary>
    public static bool IsPlainReferenceName(string? field) => field is not null && IsReferenceName(field);

    /// <summary>
    /// The WIQL for my work items in <paramref name="iterationPaths"/>: assigned to <c>@Me</c> in the project, ordered by id.
    /// </summary>
    public static string Wiql(IReadOnlyList<string> iterationPaths)
    {
        ArgumentNullException.ThrowIfNull(iterationPaths);
        var paths = string.Join(", ", iterationPaths.Select(WorkItemsClient.WiqlLiteral));
        return "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.AssignedTo] = @Me "
            + $"AND [System.IterationPath] IN ({paths}) ORDER BY [System.Id]";
    }

    /// <param name="connection">The connection.</param>
    /// <param name="states">The states cache.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <param name="lastOrderField">
    /// The order field the list read before asked for, used until the team's backlog settings are read: the read never
    /// waits for them (home's list is on the start-up path).
    /// </param>
    /// <param name="team">The connection's shared team reads; null (the phone) reads the iterations here.</param>
    public static async Task<WorkItemList> RunAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        TimeProvider time,
        CancellationToken cancellationToken,
        string? lastOrderField = null,
        TeamReads? team = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return await RunAsync(
            connection,
            states,
            time,
            team,
            (paths, ct) => connection.WorkItems.QueryIdsAsync(connection.Project, Wiql(paths), ct),
            cap: null,
            async ct => TeamBacklog.Known(connection) is not { } known ? lastOrderField
                // Known once: the kept answer, read again after TeamBacklog.MaxAge or F5.
                : (team is null ? known : await TeamBacklog.TryEnsureAsync(connection, time, ct) ?? known).OrderField,
            cancellationToken);
    }

    /// <summary>
    /// The team's work items in the relevant sprints (anyone's, in the team's area paths), at most
    /// <see cref="MaxTeamItems"/> by id: the iterations, the team's area paths, one WIQL call, then as
    /// <see cref="RunAsync(ActiveConnection, WorkItemStatesCache, TimeProvider, CancellationToken, string?, TeamReads?)"/>.
    /// </summary>
    public static async Task<WorkItemList> RunTeamAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        TimeProvider time,
        CancellationToken cancellationToken,
        string? lastOrderField = null,
        TeamReads? team = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return await RunAsync(connection, states, time, team, TeamQuery(connection, team), MaxTeamItems, TeamOrder(connection, time, team, lastOrderField), cancellationToken);
    }

    /// <summary>
    /// As <see cref="RunTeamAsync"/> for the sprints <paramref name="paths"/> names, whatever their dates, with
    /// <paramref name="sprints"/> (every team iteration) read before.
    /// </summary>
    public static Task<WorkItemList> RunTeamInAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        TimeProvider time,
        IReadOnlyList<Sprint> sprints,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(sprints);
        ArgumentNullException.ThrowIfNull(paths);
        return RunInAsync(connection, states, sprints, paths, TeamQuery(connection, null), MaxTeamItems, TeamOrder(connection, time, null, null), cancellationToken);
    }

    private static Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<int>>> TeamQuery(ActiveConnection connection, TeamReads? team) => async (paths, ct) =>
    {
        var areas = await (team?.AreasAsync(ct) ?? connection.Work.GetTeamFieldValuesAsync(connection.Project, connection.Team, ct));
        return await connection.WorkItems.QueryIdsAsync(connection.Project, TeamWiql(paths, areas), MaxTeamItems + 1, ct);
    };

    // The Sprints page needs the team's backlog settings anyway; a failure leaves the list by id. Without the shared reads (the
    // phone) those known are used whatever their age, so it sends nothing more.
    private static Func<CancellationToken, Task<string?>> TeamOrder(ActiveConnection connection, TimeProvider time, TeamReads? team, string? lastOrderField) => async ct =>
        ((team is null ? TeamBacklog.Known(connection) : null) ?? await TeamBacklog.TryEnsureAsync(connection, time, ct)) is { } backlog ? backlog.OrderField : lastOrderField;

    private static async Task<WorkItemList> RunAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        TimeProvider time,
        TeamReads? team,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<int>>> query,
        int? cap,
        Func<CancellationToken, Task<string?>> orderFieldOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(time);
        var sprints = await (team?.SprintsAsync(cancellationToken) ?? LoadSprints.RunAsync(connection, cancellationToken));
        var relevant = SprintPhaseRules.Relevant(sprints, SprintPhaseRules.Today(time), LoadSprints.ReleasingDays(connection));
        return await RunInAsync(
            connection, states, sprints, [.. relevant.Select(s => s.Sprint.Path).Distinct(StringComparer.OrdinalIgnoreCase)], query, cap, orderFieldOf, cancellationToken);
    }

    private static async Task<WorkItemList> RunInAsync(
        ActiveConnection connection,
        WorkItemStatesCache states,
        IReadOnlyList<Sprint> sprints,
        IReadOnlyList<string> paths,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<int>>> query,
        int? cap,
        Func<CancellationToken, Task<string?>> orderFieldOf,
        CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            return new WorkItemList(sprints, [], [], []);
        }

        var me = await connection.GetUserIdAsync(cancellationToken);
        var ids = await query(paths, cancellationToken);
        var mayHaveMore = cap is { } max && ids.Count > max;
        if (mayHaveMore)
        {
            ids = [.. ids.Take(cap!.Value)];
        }

        var orderField = await orderFieldOf(cancellationToken) is { } named && IsPlainReferenceName(named) ? named : null;
        var fields = WithOrder(WorkItemEnvironmentFields.BatchFields(connection.Profile), orderField);
        var environments = WorkItemEnvironmentFields.Of(connection.Profile);
        IReadOnlyList<WorkItem> items = ids.Count == 0 ? [] : await connection.WorkItems.GetBatchAsync(ids, fields, cancellationToken);
        var loaded = items.Select(i => i.Id).ToHashSet();
        var parentIds = items.Select(i => i.Parent).OfType<int>().Where(id => !loaded.Contains(id)).Distinct().ToList();
        IReadOnlyList<WorkItem> parents = parentIds.Count == 0 ? [] : await connection.WorkItems.GetBatchAsync(parentIds, fields, cancellationToken);

        var mapped = await OwnNamesAsync(connection, items.Select(i => Map(i, me, environments, orderField)), cancellationToken);
        var mappedParents = await OwnNamesAsync(connection, parents.Select(i => Map(i, me, environments, orderField)), cancellationToken);
        var typeStates = await states.ForAsync(mapped.Concat(mappedParents).Where(i => WorkItemRules.OtherProjectOf(i, connection.Project) is null).Select(i => i.Type), cancellationToken);
        return new WorkItemList(sprints, mapped, mappedParents, typeStates, mayHaveMore, orderField);
    }

    /// <summary>
    /// <paramref name="items"/> with the connected project's saved name on those of its own that carry a newer one (a
    /// renamed project), so every rule that compares names finds them its own. No request while the names match.
    /// </summary>
    public static async Task<List<WorkItemSnapshot>> OwnNamesAsync(
        ActiveConnection connection, IEnumerable<WorkItemSnapshot> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var result = items.ToList();
        for (var i = 0; i < result.Count; i++)
        {
            if (WorkItemRules.OtherProjectOf(result[i], connection.Project) is not { } name)
            {
                continue;
            }

            try
            {
                if (await connection.WorkItems.IsOwnProjectAsync(name, cancellationToken))
                {
                    result[i] = result[i] with { Project = connection.Project };
                }
            }
            catch (AdoApiException)
            {
                // Not known: it stays another project's (read-only) until a read says otherwise.
                break;
            }
        }

        return result;
    }

    /// <summary><paramref name="fields"/> with the backlog's order field, when it is known.</summary>
    internal static IReadOnlyList<string> WithOrder(IReadOnlyList<string> fields, string? orderField) =>
        orderField is null || fields.Contains(orderField, StringComparer.OrdinalIgnoreCase) ? fields : [.. fields, orderField];

    // A team field name goes into the WIQL in brackets: only letters, digits, dots and underscores.
    private static bool IsReferenceName(string field) =>
        field.Length > 0 && field.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_');

    /// <summary>
    /// Maps one work item read; <paramref name="environments"/> are the profile's environment fields
    /// (<see cref="WorkItemEnvironmentFields.Of"/>), read into <see cref="WorkItemSnapshot.Deployed"/> when given.
    /// </summary>
    public static WorkItemSnapshot Map(
        WorkItem item, Guid me, IReadOnlyList<EnvironmentField>? environments = null, string? orderField = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var assigned = item.AssignedTo;
        Guid? assignedId = Guid.TryParse(assigned?.Id, out var id) && id != Guid.Empty ? id : null;
        return new WorkItemSnapshot(
            item.Id,
            item.Rev,
            item.Type ?? string.Empty,
            item.Title ?? string.Empty,
            item.State ?? string.Empty,
            assignedId,
            assigned?.DisplayName,
            item.IterationPath,
            item.Parent,
            item.ChangedDate,
            HtmlText.ToPlainText(item.Description),
            assignedId == me,
            string.IsNullOrWhiteSpace(assigned?.Descriptor) ? null : assigned.Descriptor,
            Guid.TryParse(item.ChangedBy?.Id, out var changedBy) && changedBy != Guid.Empty ? changedBy : null,
            environments is { Count: > 0 } ? WorkItemEnvironmentFields.Read(item, environments) : null,
            string.IsNullOrWhiteSpace(assigned?.UniqueName) ? null : assigned.UniqueName,
            assigned is not null,
            orderField is not null && item.Fields is { } values && values.TryGetValue(orderField, out var order)
                && order.ValueKind == System.Text.Json.JsonValueKind.Number && order.TryGetDouble(out var number)
                ? number
                : null,
            item.TeamProject);
    }
}
