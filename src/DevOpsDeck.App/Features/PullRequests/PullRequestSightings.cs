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
            // One whose checks the list kept is as old as they are: a hidden tab's dot follows the checks.
            foreach (var read in pullRequests.GroupBy(p => p.ChecksReadAt ?? fetched))
            {
                ListSightings.For(connection).Report(read.Select(p => (PullRequestItemTab.RefOf(p.Id, connection.ItemProject), (object)p)), read.Key);
            }
        }
    }
}
