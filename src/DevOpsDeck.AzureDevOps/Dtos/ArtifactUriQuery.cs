namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>The body of Artifact Uri Query - Query (<c>ArtifactUriQuery</c>).</summary>
/// <param name="ArtifactUris">The artifact URIs to find work items for (<see cref="ArtifactUris"/> builds them).</param>
public sealed record ArtifactUriQuery(IReadOnlyList<string> ArtifactUris);

/// <summary>
/// The answer of Artifact Uri Query - Query: "a Dictionary that maps a list of work item references to the given list of
/// artifact URI".
/// </summary>
/// <param name="ArtifactUrisQueryResult">By artifact URI, the work items linked to it.</param>
public sealed record ArtifactUriQueryResult(IReadOnlyDictionary<string, IReadOnlyList<WorkItemReference>?>? ArtifactUrisQueryResult);
