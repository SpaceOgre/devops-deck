using System.Runtime.CompilerServices;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What a version waiting for approval has that the one running lacks (<see cref="IApprovalContents"/>): part of the slice's
/// public contract. Between any two tags, unlike <see cref="LoadVersionContents"/>, which reads a version against the one
/// before it. The reading is <see cref="LoadApprovalContents"/>. The version tags come from <see cref="ReleaseLists"/>, by a
/// lease held only while they are read.
/// </summary>
public sealed class ApprovalContentsSource(SyncEngine sync, SettingsStore settings) : IApprovalContents
{
    /// <summary>How long the version tags may take.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private readonly ConditionalWeakTable<ActiveConnection, LoadApprovalContents> _loaders = [];

    public bool IsLeftOut(ActiveConnection connection) => AccessSettings.Of(settings.Current, connection.Key).LeavesOut(AccessSettings.PageKey(ReleasesFeature.PageKey), AccessArea.Releases);

    public bool IsKept(ActiveConnection connection, string running, string coming)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _loaders.TryGetValue(connection, out var loader) && loader.IsKept(running, coming);
    }

    public async Task<ApprovalContents> ReadAsync(ActiveConnection connection, string running, string coming, bool again, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(coming);
        if (IsLeftOut(connection) || connection.Profile.Versioning is null)
        {
            return NotRead(running, coming, "What is new is left out: Azure DevOps refused to show the repositories.");
        }

        var loader = LoaderOf(connection);
        if (loader.Holds(running, coming))
        {
            return await loader.RunAsync(null, running, coming, again, ReadsWorkItems(connection), cancellationToken);
        }

        var (data, problem) = await TagsAsync(connection, running, coming, cancellationToken);
        return data is null || Tag(data, running) is null || Tag(data, coming) is null
            ? NotRead(running, coming, problem ?? $"What is new could not be read: the tag {(data is null || Tag(data, running) is null ? running : coming)} was not found.")
            : await loader.RunAsync(data, running, coming, again, ReadsWorkItems(connection), cancellationToken);
    }

    private LoadApprovalContents LoaderOf(ActiveConnection connection) => _loaders.GetValue(connection, c => new LoadApprovalContents(c, sync.Store, sync.Time));

    private bool ReadsWorkItems(ActiveConnection connection) => !AccessSettings.Of(settings.Current, connection.Key).IsRefused(AccessArea.WorkItems);

    private static VersionTag? Tag(ReleaseData data, string name) => data.Tags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));

    private static ApprovalContents NotRead(string running, string coming, string problem) => new(running, coming, null, 0, false, [], [], problem, Read: false);

    // The tags a page holds, else read now. A page may have read them before the coming tag was made: then once more.
    private async Task<(ReleaseData? Data, string? Problem)> TagsAsync(ActiveConnection connection, string running, string coming, CancellationToken cancellationToken)
    {
        bool Has(ReleaseData? data) => data is not null && Tag(data, running) is not null && Tag(data, coming) is not null;

        if (ReleaseLists.Peek(connection)?.Value is { } held && Has(held))
        {
            return (held, null);
        }

        using var lease = ReleaseLists.Acquire(connection, sync);
        var lists = lease.Value;
        var wasRead = lists.Source.FirstLoad.IsCompleted;
        try
        {
            await lists.WhenLoadedAsync().WaitAsync(Wait, cancellationToken);
            if (wasRead && !Has(lists.Value))
            {
                await lists.Source.RefreshNowAsync().WaitAsync(Wait, cancellationToken);
            }
        }
        catch (TimeoutException)
        {
            return (null, "What is new could not be read: the version tags did not come in time.");
        }

        return Has(lists.Value) || lists.Error is not { } error ? (lists.Value, null) : (null, $"What is new could not be read: {error}");
    }
}
