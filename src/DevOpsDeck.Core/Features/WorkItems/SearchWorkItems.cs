using System.Text.Json;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>A work item the search service found, as it answers: not read from the work item itself.</summary>
public sealed record FoundWorkItem(int Id, string Type, string Title, string State);

/// <summary>What one search found.</summary>
/// <param name="Items">At most the number asked for; one without a readable id is left out.</param>
/// <param name="Received">How many results came, with those left out.</param>
/// <param name="Total">How many there are in all.</param>
/// <param name="Note">Why nothing was found, when the service says so, else null.</param>
public sealed record FoundWorkItems(IReadOnlyList<FoundWorkItem> Items, int Received, int Total, string? Note);

/// <summary>Searches the connected project's work items: one request to the search service, which only reads.</summary>
public static class SearchWorkItems
{
    public static async Task<FoundWorkItems> RunAsync(ActiveConnection connection, string text, int top, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var answer = await connection.Search.SearchWorkItemsAsync(connection.Project, text, top, cancellationToken);
        var results = answer.Results ?? [];
        var items = new List<FoundWorkItem>();
        foreach (var result in results.Take(top))
        {
            if (Field(result, "system.id") is { } written && ItemAddresses.IdOf(written) is { } id)
            {
                items.Add(new FoundWorkItem(
                    id,
                    Field(result, "system.workitemtype") ?? string.Empty,
                    Field(result, "system.title") ?? string.Empty,
                    Field(result, "system.state") ?? string.Empty));
            }
        }

        return new FoundWorkItems(items, results.Count, answer.Count ?? results.Count, SearchText.Note(answer.InfoCode));
    }

    // A field by its reference name, whatever its case, as plain text.
    private static string? Field(WorkItemSearchResult result, string name)
    {
        foreach (var (key, value) in result.Fields ?? new Dictionary<string, JsonElement>())
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                return value.ValueKind switch
                {
                    JsonValueKind.String => SearchText.Plain(value.GetString()),
                    JsonValueKind.Number => value.GetRawText(),
                    _ => null,
                };
            }
        }

        return null;
    }
}
