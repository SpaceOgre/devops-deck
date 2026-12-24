using System.Runtime.CompilerServices;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One state of a type and the category Azure DevOps maps it to (the backlog configuration's mapped states).</summary>
/// <param name="Type">The work item type.</param>
/// <param name="State">The state's name.</param>
/// <param name="Category">Its category.</param>
public sealed record TypeStateCategory(string Type, string State, WorkItemStateCategory Category);

/// <summary>One level of the team's backlog, as its configuration names it: the requirement level, or a portfolio level above it.</summary>
/// <param name="Id">The level's category (<c>Custom.IdeaCategory</c>): what the app remembers, since the name can change.</param>
/// <param name="Name">Its name (<c>Ideas</c>).</param>
/// <param name="Types">The types on it.</param>
/// <param name="DefaultType">The type a new item on it gets; null when not sent.</param>
/// <param name="IsRequirement">Whether it is the requirement level, whose items go into sprints.</param>
/// <param name="IsHidden">Whether the team hides it: it is no choice, but still the parents of the level below.</param>
public sealed record BacklogLevel(
    string Id, string Name, IReadOnlyList<string> Types, string? DefaultType, bool IsRequirement = false, bool IsHidden = false);

/// <summary>The fields that say how big an item is, as the team's configuration names them.</summary>
/// <param name="Estimate">The estimate's field; null when the configuration names none.</param>
/// <param name="EstimateName">What people call it (<c>Story Points</c>), from a backlog level's columns; null when no column shows it.</param>
/// <param name="Remaining">The remaining work's field; null when the configuration names none.</param>
/// <param name="RemainingName">What people call it; null when no column shows it.</param>
public sealed record BacklogSizeFields(string? Estimate, string? EstimateName, string? Remaining, string? RemainingName);

/// <summary>
/// The team's backlog as its own configuration says (never a hardcoded type list): which types are on the requirement
/// level (stories) and the task level (tasks, and bugs when the team keeps them there), the field the backlog is ordered
/// by, the backlog iteration (where an item in no sprint sits), the bugs setting as sent, and each type's states by
/// category. Part of the slice's public contract: the Sprints page's Backlog view and Move to sprint read it. Cached as
/// JSON with the backlog's list.
/// </summary>
/// <param name="RequirementTypes">The requirement level's types (<c>User Story</c>), from <c>requirementBacklog</c>.</param>
/// <param name="TaskTypes">The task level's types (<c>Task</c>, <c>Bug</c> when bugs are tasks), from <c>taskBacklog</c>.</param>
/// <param name="OrderField">
/// The backlog's order field (<c>backlogFields.typeFields["Order"]</c>: <c>Microsoft.VSTS.Common.StackRank</c> in Agile,
/// Basic and CMMI, <c>Microsoft.VSTS.Common.BacklogPriority</c> in Scrum; lower first); null when the configuration names
/// none (the backlog is then read by id).
/// </param>
/// <param name="BacklogIterationPath">The backlog iteration as a work item's iteration path (<c>Sample Project</c>).</param>
/// <param name="BugsBehavior">Where the team keeps bugs, as sent (<c>asTasks</c>, <c>asRequirements</c>, <c>off</c>), for the docs and tests.</param>
/// <param name="States">Each type's states and their categories.</param>
/// <param name="DefaultRequirementType">The type a new story gets (<c>requirementBacklog.defaultWorkItemType</c>); null when not sent.</param>
/// <param name="ParentTypes">The types of the portfolio level right above the requirement level (Feature); null or empty when none.</param>
/// <param name="Levels">Every level but the task level, highest first; null in a value cached before levels were read.</param>
/// <param name="Sizes">The estimate and remaining work fields; null in a value cached before they were read.</param>
public sealed record TeamBacklog(
    IReadOnlyList<string> RequirementTypes,
    IReadOnlyList<string> TaskTypes,
    string? OrderField,
    string BacklogIterationPath,
    string? BugsBehavior,
    IReadOnlyList<TypeStateCategory> States,
    string? DefaultRequirementType = null,
    IReadOnlyList<string>? ParentTypes = null,
    IReadOnlyList<BacklogLevel>? Levels = null,
    BacklogSizeFields? Sizes = null)
{
    /// <summary>How long the team's settings are used before they are read again without F5: the app stays open for weeks.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

    private static readonly ConditionalWeakTable<ActiveConnection, TeamBacklog> _known = new();
    private static readonly ConditionalWeakTable<ActiveConnection, SharedRead<TeamBacklog>> _reads = new();

    /// <summary>Whether <paramref name="type"/> is on the requirement level (what Move to sprint moves).</summary>
    public bool IsRequirement(string type) => RequirementTypes.Contains(type, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The settings as portfolio level <paramref name="levelId"/> sees them: its types, default type and the types of the
    /// level above take the requirement level's place, so the backlog's rules (what is listed, what is finished, what a new
    /// item is, what can be its parent) are the same functions for every level. Null when the team has no such level, hides
    /// it, or it is the requirement level itself.
    /// </summary>
    public TeamBacklog? At(string levelId)
    {
        var levels = (Levels ?? []).ToList();
        var index = levels.FindIndex(l => string.Equals(l.Id, levelId, StringComparison.OrdinalIgnoreCase));
        return index < 0 || levels[index] is { IsHidden: true } or { IsRequirement: true }
            ? null
            : this with
            {
                RequirementTypes = levels[index].Types,
                DefaultRequirementType = levels[index].DefaultType,
                ParentTypes = index == 0 ? [] : levels[index - 1].Types,
            };
    }

    /// <summary>
    /// Whether an item of <paramref name="type"/> heads the items under it: its type is on the team's own requirement level.
    /// Until the team's settings are known on <paramref name="connection"/>, the types the standard processes have there say.
    /// </summary>
    public static bool IsStory(ActiveConnection connection, string type) =>
        Known(connection)?.IsRequirement(type) ?? WorkItemRules.IsStory(type);

    /// <summary>The requirement level's types in words: <c>User Story</c>, <c>User Story or Bug</c>.</summary>
    public string RequirementWords => RequirementTypes.Count == 0 ? "requirement-level items" : string.Join(" or ", RequirementTypes);

    /// <summary>
    /// The category of <paramref name="state"/> of <paramref name="type"/>: from the configuration's mapped states, else
    /// from the type's own states (<paramref name="typeStates"/>, read through the states cache) when the configuration
    /// maps no state of that type or not this one; <see cref="WorkItemStateCategory.Unknown"/> when neither knows it.
    /// </summary>
    public WorkItemStateCategory CategoryOf(string type, string state, IReadOnlyList<WorkItemTypeStates>? typeStates = null)
    {
        var mapped = States.FirstOrDefault(s => string.Equals(s.Type, type, StringComparison.OrdinalIgnoreCase)
            && string.Equals(s.State, state, StringComparison.OrdinalIgnoreCase))?.Category;
        if (mapped is { } category and not WorkItemStateCategory.Unknown)
        {
            return category;
        }

        return typeStates?.FirstOrDefault(t => string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase))?.States
            .FirstOrDefault(s => string.Equals(s.Name, state, StringComparison.OrdinalIgnoreCase))?.Category ?? WorkItemStateCategory.Unknown;
    }

    /// <summary>
    /// The states of <paramref name="types"/> that are completed or removed (left out of the backlog), decided state by state
    /// (<see cref="CategoryOf"/>): the configuration's mapping, and for a state it does not map, the type's own
    /// (<paramref name="typeStates"/>). A configuration may map a type and still leave its Removed state out.
    /// </summary>
    public IReadOnlyList<string> ClosedStates(IEnumerable<string> types, IReadOnlyList<WorkItemTypeStates>? typeStates = null)
    {
        ArgumentNullException.ThrowIfNull(types);
        var wanted = types.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. States.Select(s => (s.Type, s.State))
            .Concat((typeStates ?? []).SelectMany(t => t.States.Select(s => (t.Type, State: s.Name))))
            .Where(s => wanted.Contains(s.Type)
                && CategoryOf(s.Type, s.State, typeStates) is WorkItemStateCategory.Completed or WorkItemStateCategory.Removed)
            .Select(s => s.State)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Whether <paramref name="iterationPath"/> is on the backlog, in no sprint: equal to or under the backlog iteration
    /// (the documented rule for what a team's backlog holds) and none of the team's iterations (its sprints).
    /// </summary>
    public bool InBacklog(string? iterationPath, IReadOnlyList<Sprint> teamSprints)
    {
        ArgumentNullException.ThrowIfNull(teamSprints);
        if (iterationPath is not { Length: > 0 } path)
        {
            return false;
        }

        var under = string.Equals(path, BacklogIterationPath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(BacklogIterationPath + "\\", StringComparison.OrdinalIgnoreCase);
        return under && !teamSprints.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The backlog last read for <paramref name="connection"/> (the Sprints page reads it), or null before.</summary>
    public static TeamBacklog? Known(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _known.TryGetValue(connection, out var backlog) ? backlog : null;
    }

    /// <summary>Keeps <paramref name="backlog"/> as the one last read for <paramref name="connection"/>.</summary>
    public static void Remember(ActiveConnection connection, TeamBacklog backlog)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(backlog);
        _known.AddOrUpdate(connection, backlog);
    }

    /// <summary>
    /// The team's backlog settings, read once for <paramref name="connection"/> (2 requests) and shared by every caller, also
    /// those that ask meanwhile, on any thread; read again after <see cref="MaxAge"/> or <see cref="Outdate"/> (F5). Throws what the read did; a
    /// failure is not kept, so a later call tries again.
    /// </summary>
    public static Task<TeamBacklog> GetAsync(ActiveConnection connection, TimeProvider time, CancellationToken cancellationToken) =>
        ReadOf(connection, time).GetAsync(cancellationToken);

    /// <summary>
    /// As <see cref="GetAsync"/>, null when it could not be read: for the lists that are shown without the backlog's order
    /// rather than failed by it.
    /// </summary>
    public static async Task<TeamBacklog?> TryEnsureAsync(ActiveConnection connection, TimeProvider time, CancellationToken cancellationToken)
    {
        try
        {
            return await GetAsync(connection, time, cancellationToken);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            // Whatever went wrong: the lists that ask are shown without the order, never failed by it.
            return null;
        }
    }

    /// <summary>The settings are read again when they are next needed; <see cref="Known"/> stays until then.</summary>
    public static void Outdate(ActiveConnection connection, TimeProvider time) => ReadOf(connection, time).Outdate();

    private static SharedRead<TeamBacklog> ReadOf(ActiveConnection connection, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _reads.GetValue(connection, c => new(() => LoadAsync(c), time, MaxAge));
    }

    /// <summary>
    /// The backlog iteration's path as work items carry it. Teamsettings sends it relative to the project (<c>""</c> for the
    /// project's root, <c>\Release 1</c>), as Microsoft's sample shows; an absolute path (starting with the project's name)
    /// and the classification form (<c>\Project\Iteration\Release 1</c>) are read too, since which one Azure DevOps
    /// sends is not documented (assumed: docs/agents/quirks.md).
    /// </summary>
    public static string IterationPathOf(string project, TeamSettingsIteration? iteration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        var parts = (iteration?.Path ?? string.Empty).Split('\\', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 0 && string.Equals(parts[0], project, StringComparison.OrdinalIgnoreCase))
        {
            parts.RemoveAt(0);
        }

        if (parts.Count > 0 && string.Equals(parts[0], "Iteration", StringComparison.OrdinalIgnoreCase))
        {
            parts.RemoveAt(0);
        }

        return parts.Count == 0 ? project : $"{project}\\{string.Join('\\', parts)}";
    }

    /// <summary>Maps the two reads into the slice's shape.</summary>
    public static TeamBacklog Of(string project, TeamSetting settings, BacklogConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(configuration);
        static List<string> Types(BacklogLevelConfiguration? level) =>
            [.. (level?.WorkItemTypes ?? []).Select(t => t.Name).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        var order = configuration.BacklogFields?.OrderField;
        var estimate = configuration.BacklogFields?.EffortField;
        var remaining = configuration.BacklogFields?.RemainingWorkField;
        string? NameOf(string? field) => field is null ? null
            : new[] { configuration.RequirementBacklog, configuration.TaskBacklog }.Concat(configuration.PortfolioBacklogs ?? [])
                .SelectMany(l => l?.ColumnFields ?? [])
                .FirstOrDefault(c => string.Equals(c.ColumnFieldReference?.ReferenceName, field, StringComparison.OrdinalIgnoreCase))?.ColumnFieldReference?.Name is { Length: > 0 } name
                ? name
                : null;
        var states = new List<TypeStateCategory>();
        foreach (var type in configuration.WorkItemTypeMappedStates ?? [])
        {
            if (type.WorkItemTypeName is not { Length: > 0 } name)
            {
                continue;
            }

            foreach (var (state, category) in type.States ?? new Dictionary<string, string>())
            {
                states.Add(new TypeStateCategory(name, state, Enum.TryParse<WorkItemStateCategory>(category, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
                    ? parsed
                    : WorkItemStateCategory.Unknown));
            }
        }

        var hidden = (configuration.HiddenBacklogs ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        BacklogLevel? Level(BacklogLevelConfiguration? level, bool isRequirement) =>
            Types(level) is { Count: > 0 } types && (level!.Id ?? level.Name) is { Length: > 0 } id
                ? new(id, level.Name is { Length: > 0 } name ? name : types[0], types, level.DefaultWorkItemType?.Name, isRequirement,
                    level.IsHidden == true || hidden.Contains(id))
                : null;
        var portfolio = (configuration.PortfolioBacklogs ?? []).OrderByDescending(l => l.Rank ?? int.MinValue).Select(l => Level(l, false));

        return new TeamBacklog(
            Types(configuration.RequirementBacklog),
            Types(configuration.TaskBacklog),
            order,
            IterationPathOf(project, settings.BacklogIteration),
            configuration.BugsBehavior ?? settings.BugsBehavior,
            states,
            configuration.RequirementBacklog?.DefaultWorkItemType?.Name,
            Types(configuration.PortfolioBacklogs?
                .Where(l => l.Rank is { } rank && rank > (configuration.RequirementBacklog?.Rank ?? 0))
                .MinBy(l => l.Rank)),
            [.. portfolio.Append(Level(configuration.RequirementBacklog, true)).OfType<BacklogLevel>()],
            new BacklogSizeFields(estimate, NameOf(estimate), remaining, NameOf(remaining)));
    }

    /// <summary>Reads the team's settings and backlog configuration now (2 requests), for every other caller too.</summary>
    public static Task<TeamBacklog> ReadAsync(ActiveConnection connection, TimeProvider time, CancellationToken cancellationToken) =>
        ReadOf(connection, time).ReadAsync(cancellationToken);

    private static async Task<TeamBacklog> LoadAsync(ActiveConnection connection)
    {
        var settings = await connection.Work.GetTeamSettingsAsync(connection.Project, connection.Team, CancellationToken.None);
        var configuration = await connection.Work.GetBacklogConfigurationAsync(connection.Project, connection.Team, CancellationToken.None);
        var backlog = Of(connection.Project, settings, configuration);
        Remember(connection, backlog);
        return backlog;
    }
}
