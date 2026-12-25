namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// A variable group of a project's Library (Variablegroups - Get Variable Groups). Names and values may be sensitive also
/// when they are not marked secret, so its text (<see cref="ToString"/>) holds neither.
/// </summary>
/// <param name="Id">Its id, the same in every project it is shared with.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">What it is for, in its owner's words.</param>
/// <param name="Type"><c>Vsts</c> for values kept in Azure DevOps, <c>AzureKeyVault</c> for one linked to a vault; an open set.</param>
/// <param name="IsShared">Whether other projects use it too.</param>
/// <param name="ModifiedBy">Who changed it last.</param>
/// <param name="ModifiedOn">When it was changed last.</param>
/// <param name="Variables">Its variables by name.</param>
/// <param name="VariableGroupProjectReferences">The projects it is in, when Azure DevOps sends them.</param>
public sealed record VariableGroup(
    int Id,
    string? Name,
    string? Description,
    string? Type,
    bool IsShared,
    IdentityRef? ModifiedBy,
    DateTimeOffset? ModifiedOn,
    IReadOnlyDictionary<string, VariableValue?>? Variables,
    IReadOnlyList<VariableGroupProjectReference>? VariableGroupProjectReferences)
{
    public override string ToString() => $"Variable group {Id}";
}

/// <summary>A variable group's id alone, for a list whose other contents are not wanted.</summary>
public sealed record VariableGroupId(int Id);

/// <summary>A variable of a group. Its text never holds the value.</summary>
/// <param name="Value">The value; null for a secret, whose value Azure DevOps never sends.</param>
/// <param name="IsSecret">Whether it is a secret; left out by Azure DevOps when it is not.</param>
/// <param name="IsReadOnly">Whether a run may not change it.</param>
public sealed record VariableValue(string? Value, bool IsSecret, bool IsReadOnly)
{
    public override string ToString() => IsSecret ? "Secret variable" : "Variable";
}

/// <summary>A project a variable group is in.</summary>
/// <param name="ProjectReference">The project.</param>
/// <param name="Name">The group's name there.</param>
public sealed record VariableGroupProjectReference(VariableGroupProject? ProjectReference, string? Name)
{
    public override string ToString() => "Project reference";
}

/// <summary>The project of a <see cref="VariableGroupProjectReference"/>.</summary>
public sealed record VariableGroupProject(Guid Id, string? Name);
