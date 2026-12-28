namespace DevOpsDeck.App.Shared.Settings;

/// <summary>What the Releases page remembers per user in <c>settings.json</c> as <c>releases</c> (never in a profile).</summary>
/// <param name="HeadFolded">
/// Whether the calendar over the list is folded away, as the user last chose; null: by the number of environments.
/// </param>
public sealed record ReleasesPageSettings(bool? HeadFolded = null);
