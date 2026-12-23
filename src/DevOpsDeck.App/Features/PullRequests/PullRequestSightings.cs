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
            ListSightings.For(connection).Report(pullRequests.Select(p => (PullRequestItemTab.RefOf(p.Id), (object)p)), fetched);
        }
    }
}
