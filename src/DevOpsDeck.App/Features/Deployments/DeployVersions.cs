using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The version tags the Deploy dialog offers to a tag mode, read through the Releases slice's public contract
/// (<see cref="ReleaseLists"/>, as the Releases page reads the Deployments core's): its value while a page leases it (no
/// request), else a lease held only until its first value is in (the cached tags at once, else its first read: 6 requests
/// on an empty store, 2 after) and then let go. Without <c>versioning</c> nothing is read and the dialog offers the versions
/// the targets' deployments carry (<see cref="DeploymentActionRules.Versions"/>).
/// </summary>
public static class DeployVersions
{
    /// <summary>How long the dialog waits for the tags before it opens with the versions the deployments carry.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    /// <summary>The version tags of <paramref name="connection"/>'s versioned repository, newest first; empty without <c>versioning</c>.</summary>
    public static async Task<IReadOnlyList<DeployVersion>> TagsAsync(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        if (!connection.Profile.HasVersioning)
        {
            return [];
        }

        if (ReleaseLists.Peek(connection)?.Value is { } held)
        {
            return Map(held);
        }

        using var lease = ReleaseLists.Acquire(connection, sync);
        try
        {
            await lease.Value.WhenLoadedAsync().WaitAsync(Wait);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Not read in time, or the read failed: the dialog opens with what the deployments carry.
        }

        return lease.Value.Value is { } data ? Map(data) : [];
    }

    private static List<DeployVersion> Map(ReleaseData data) => [.. data.Tags.Select(t => new DeployVersion(t.Name, t.Version))];
}
