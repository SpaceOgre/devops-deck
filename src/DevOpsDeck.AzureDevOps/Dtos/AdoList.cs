namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>The <c>{ "count": n, "value": [...] }</c> envelope most Azure DevOps list endpoints return.</summary>
/// <param name="Count">The number of items in <paramref name="Value"/> (this page, not the total).</param>
/// <param name="Value">The items.</param>
public sealed record AdoList<T>(int Count, IReadOnlyList<T> Value);
