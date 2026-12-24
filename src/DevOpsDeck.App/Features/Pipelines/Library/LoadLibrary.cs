using DevOpsDeck.App.Shared.Connection;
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
        return Map(await connection.VariableGroups.ListAsync(connection.Project, MaxGroups + 1, cancellationToken), connection.ProjectId);
    }

    /// <summary>The answer as the view keeps it: each group once, at most <paramref name="max"/>, by name.</summary>
    public static LibraryGroupList Map(IReadOnlyList<VariableGroup> groups, Guid project, int max = MaxGroups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var distinct = groups.Where(g => g.Id > 0).DistinctBy(g => g.Id).ToList();
        return new LibraryGroupList(
            [
                .. distinct
                    .Take(max)
                    .Select(g => Map(g, project))
                    .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(g => g.Id),
            ],
            distinct.Count > max);
    }

    private static LibraryGroup Map(VariableGroup group, Guid project)
    {
        var isKeyVault = string.Equals(group.Type, KeyVaultType, StringComparison.OrdinalIgnoreCase);
        var others = (group.VariableGroupProjectReferences ?? []).Select(r => r.ProjectReference).OfType<VariableGroupProject>().Where(p => p.Id != project).ToList();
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
            ]);
    }

    // A value that came with a secret all the same is dropped here, so no later step can show or copy it.
    private static LibraryValue ValueOf(VariableValue? variable, bool isKeyVault) =>
        isKeyVault || variable?.IsSecret == true ? new LibraryValue.Secret()
        : variable?.Value is { } text ? new LibraryValue.Shown(text)
        : new LibraryValue.Missing();
}
