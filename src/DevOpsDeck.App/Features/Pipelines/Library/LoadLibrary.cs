using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines.Library;

// Names and values may be sensitive also when they are not marked secret. They live in memory only: none of these types has
// a JSON context, and the text of each (ToString, which an error or a log line could end up with) names no variable.

/// <summary>What is known of a variable's value.</summary>
public closed record LibraryValue
{
    public sealed override string ToString() => "Value";

    /// <summary>The value, which may be empty.</summary>
    public sealed record Shown(string Text) : LibraryValue;

    /// <summary>A secret, or a variable of a Key Vault group: Azure DevOps never sends it.</summary>
    public sealed record Secret : LibraryValue;

    /// <summary>Not a secret, and yet no value came.</summary>
    public sealed record Missing : LibraryValue;
}

/// <summary>A variable of a group.</summary>
public sealed record LibraryVariable(string Name, LibraryValue Value)
{
    public override string ToString() => "Variable";
}

/// <summary>A project that uses a group. Its id is empty when Azure DevOps left it out.</summary>
public sealed record LibraryProject(Guid Id, string Name)
{
    public override string ToString() => "Project";
}

/// <summary>A variable group as the Library shows it.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">What it is for; empty without one.</param>
/// <param name="IsKeyVault">Whether it is linked to an Azure Key Vault: only names are known.</param>
/// <param name="IsInOtherProjects">Whether other projects use it too.</param>
/// <param name="OtherProjects">Those of them Azure DevOps named.</param>
/// <param name="ChangedBy">Who changed it last; empty when not known.</param>
/// <param name="ChangedAt">When it was changed last.</param>
/// <param name="Variables">Its variables, by name.</param>
public sealed record LibraryGroup(
    int Id,
    string Name,
    string Description,
    bool IsKeyVault,
    bool IsInOtherProjects,
    IReadOnlyList<string> OtherProjects,
    string ChangedBy,
    DateTimeOffset? ChangedAt,
    IReadOnlyList<LibraryVariable> Variables)
{
    /// <summary>The same other projects, by id: a read for an edit must name each of them too.</summary>
    public IReadOnlyList<LibraryProject> Others { get; init; } = [];

    /// <summary>Whether this person may change it, as Azure DevOps says; null when that is not known.</summary>
    public bool? MayManage { get; init; }

    public override string ToString() => $"Variable group {Id}";
}

/// <summary>The project's variable groups, by name.</summary>
/// <param name="Groups">Each group once, at most <see cref="LoadLibrary.MaxGroups"/>.</param>
/// <param name="Truncated">Whether the project has more.</param>
public sealed record LibraryGroupList(IReadOnlyList<LibraryGroup> Groups, bool Truncated = false)
{
    public override string ToString() => $"{Groups.Count} variable groups";
}

/// <summary>Reads the project's variable groups with their variables: one request per hundred groups.</summary>
public static class LoadLibrary
{
    /// <summary>How many groups are kept, the newest: one more is asked for, to know that there are more.</summary>
    public const int MaxGroups = 1000;

    private const string KeyVaultType = "AzureKeyVault";

    /// <summary>The list's name in the log and for its project. Nothing is stored under it.</summary>
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source("distributedtask/variablegroups");
    }

    public static async Task<LibraryGroupList> RunAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Map(await connection.VariableGroups.ListAsync(connection.Project, MaxGroups + 1, cancellationToken), connection.ProjectId, connection.Project);
    }

    /// <summary>Which groups the person may change; null when Azure DevOps does not say.</summary>
    public static async Task<IReadOnlyList<int>?> ManageableAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        try
        {
            return await connection.VariableGroups.ListManageableAsync(connection.Project, MaxGroups + 1, cancellationToken);
        }
        catch (AdoApiException)
        {
            return null;
        }
    }

    /// <summary>The answer as the view keeps it: each group once, at most <paramref name="max"/>, by name.</summary>
    /// <param name="groups">The answer.</param>
    /// <param name="project">This project's id.</param>
    /// <param name="projectName">Its name, which tells it from others where an id is not known.</param>
    /// <param name="max">How many are kept.</param>
    public static LibraryGroupList Map(IReadOnlyList<VariableGroup> groups, Guid project, string projectName, int max = MaxGroups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var distinct = groups.Where(g => g.Id > 0).DistinctBy(g => g.Id).ToList();
        return new LibraryGroupList(
            [
                .. distinct
                    .Take(max)
                    .Select(g => Map(g, p => IsOther(p, project, projectName)))
                    .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(g => g.Id),
            ],
            distinct.Count > max);
    }

    // By id. Without one (a settings file edited by hand, an answer that leaves it out) by name, and one that cannot be told is
    // not called another.
    private static bool IsOther(VariableGroupProject named, Guid project, string projectName) =>
        named.Id != Guid.Empty && project != Guid.Empty
            ? named.Id != project
            : !string.IsNullOrEmpty(named.Name) && !string.Equals(named.Name, projectName, StringComparison.OrdinalIgnoreCase);

    private static LibraryGroup Map(VariableGroup group, Func<VariableGroupProject, bool> isOther)
    {
        var isKeyVault = string.Equals(group.Type, KeyVaultType, StringComparison.OrdinalIgnoreCase);
        var others = (group.VariableGroupProjectReferences ?? []).Select(r => r.ProjectReference).OfType<VariableGroupProject>().Where(isOther).ToList();
        return new LibraryGroup(
            group.Id,
            string.IsNullOrWhiteSpace(group.Name) ? $"Variable group {group.Id}" : group.Name,
            group.Description?.Trim() ?? string.Empty,
            isKeyVault,
            group.IsShared || others.Count > 0,
            [.. others.Select(p => p.Name).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)],
            group.ModifiedBy?.DisplayName ?? string.Empty,
            group.ModifiedOn,
            [
                .. (group.Variables ?? new Dictionary<string, VariableValue?>())
                    .Select(v => new LibraryVariable(v.Key, ValueOf(v.Value, isKeyVault)))
                    .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(v => v.Name, StringComparer.Ordinal),
            ])
        { Others = [.. others.Select(p => new LibraryProject(p.Id, p.Name ?? string.Empty))] };
    }

    // A value that came with a secret all the same is dropped here, so no later step can show or copy it.
    private static LibraryValue ValueOf(VariableValue? variable, bool isKeyVault) =>
        isKeyVault || variable?.IsSecret == true ? new LibraryValue.Secret()
        : variable?.Value is { } text ? new LibraryValue.Shown(text)
        : new LibraryValue.Missing();
}
