namespace DevOpsDeck.AzureDevOps;

/// <summary>An answer with the version of what it is about.</summary>
/// <param name="Value">What was read, or what a write answered.</param>
/// <param name="Version">Its version as the service wrote it (<c>ETag</c>), or null when it named none.</param>
/// <param name="IsCreated">Whether a write made it (HTTP 201), not changed what was there.</param>
public sealed record Versioned<T>(T Value, string? Version, bool IsCreated)
    where T : class;
