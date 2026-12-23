namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// A team's field values (<c>work/teamsettings/teamfieldvalues</c>): the area paths whose work items are the team's
/// (the team field is <c>System.AreaPath</c> unless a process changed it).
/// </summary>
/// <param name="Field">The team field.</param>
/// <param name="DefaultValue">The default area path of new items.</param>
/// <param name="Values">The area paths, each with or without the areas under it.</param>
public sealed record TeamFieldValues(FieldReference? Field, string? DefaultValue, IReadOnlyList<TeamFieldValue>? Values);

/// <summary>A field by reference name.</summary>
/// <param name="ReferenceName">The reference name (<c>System.AreaPath</c>).</param>
/// <param name="Url">Its REST URL.</param>
public sealed record FieldReference(string? ReferenceName, string? Url);

/// <summary>One of a team's area paths.</summary>
/// <param name="Value">The area path (<c>Project\Web</c>).</param>
/// <param name="IncludeChildren">Whether the areas under it are the team's too.</param>
public sealed record TeamFieldValue(string Value, bool IncludeChildren);
