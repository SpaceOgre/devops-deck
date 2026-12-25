using System.Globalization;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The work items group of the palette's search: one request to the search service. A row's icon is its type's; the
/// type's colour comes from what is already known (a running list, else the states kept from an earlier read), never from a
/// request of its own, so it is neutral for a type not seen yet.
/// </summary>
public static class WorkItemSearch
{
    public static PaletteSearchSource Source { get; } = new(
        "Work items",
        KindIcons.WorkItem,
        "Work Items",
        "All work items in the browser",
        ReadAsync,
        (connection, text) => SearchText.Page(connection, text, "workitem"));

    /// <summary>Searches the work items of the context's project.</summary>
    public static async Task<SearchAnswer> ReadAsync(FeatureContext context, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var services = context.Services;
        var connection = context.RequireConnection();
        var answer = await SearchWorkItems.RunAsync(connection, text, PaletteSearch.MaxHits, cancellationToken);
        var known = RunningWorkItems.Of(connection);
        var states = WorkItemStatesCache.For(connection, services.Sync.Store, services.Time);
        var colours = new Dictionary<string, HexColour?>(StringComparer.OrdinalIgnoreCase);
        var hits = new List<SearchHit>();
        foreach (var (id, type, title, state) in answer.Items)
        {
            if (!colours.TryGetValue(type, out var colour))
            {
                colour = known.Select(k => WorkItemRules.TypeColourOf(k.List, type)).FirstOrDefault(c => c is not null)
                    ?? HexColour.Parse((await states.PeekAsync(type, cancellationToken))?.Color);
                colours[type] = colour;
            }

            hits.Add(new SearchHit(
                $"#{id.ToString(CultureInfo.InvariantCulture)} {title}",
                state,
                WorkItemRules.IconKey(type),
                colour,
                WorkItemItemTab.RefOf(id, connection.ItemProject),
                OpenWorkItemInBrowser.Url(connection, id)));
        }

        return new SearchAnswer(hits, answer.Total, answer.Received, answer.Note);
    }
}
