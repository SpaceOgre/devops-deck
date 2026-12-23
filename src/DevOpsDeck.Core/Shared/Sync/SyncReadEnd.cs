using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>How one read of a list ended (<see cref="SyncEngine.ReadEnded"/>).</summary>
/// <param name="Connection">The connection's cache key.</param>
/// <param name="Source">The source's key.</param>
/// <param name="Area">The part of Azure DevOps it reads.</param>
/// <param name="ReadsPartOfArea">Whether it asks for chosen pipelines only (<see cref="SyncSourceOptions.ReadsPartOfArea"/>).</param>
/// <param name="Succeeded">Whether Azure DevOps answered with a value.</param>
/// <param name="Failure">Azure DevOps' failure; null for a success and for a failure of the app's own.</param>
public sealed record SyncReadEnd(string Connection, string Source, AccessArea Area, bool ReadsPartOfArea, bool Succeeded, AdoApiException? Failure);
