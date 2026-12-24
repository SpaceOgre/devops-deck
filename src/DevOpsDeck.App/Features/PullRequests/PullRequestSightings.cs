using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Tells <see cref="ListSightings"/> about the pull requests a list has read.</summary>
internal static class PullRequestSightings
{
    public static void Report(ActiveConnection connection, IReadOnlyList<PullRequestSnapshot> pullRequests, DateTimeOffset? at)
    {
        if (at is { } fetched)
        {
            // One whose details the list kept is as old as they are.
            foreach (var read in pullRequests.GroupBy(p => p.DetailsReadAt ?? fetched))
            {
                ListSightings.For(connection).Report(read.Select(p => (PullRequestItemTab.RefOf(p.Id), (object)p)), read.Key);
            }
        }
    }
}
