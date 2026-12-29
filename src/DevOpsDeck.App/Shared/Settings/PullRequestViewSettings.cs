using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>A view the user saved on the Pull requests page: a scope and filters under a name.</summary>
/// <param name="Name">The name shown in the switcher and the palette; unique, ignoring case.</param>
/// <param name="Scope">Mine or all active.</param>
/// <param name="Filter">The filters.</param>
public sealed record SavedPullRequestView(string Name, PullRequestScope Scope, PullRequestFilter Filter);

/// <summary>
/// The Pull requests page's saved views and the view last shown, kept per user in <c>settings.json</c> as
/// <c>pullRequestViews</c> (never in a profile). An older file without it reads as <see cref="Default"/>: no saved views,
/// Mine.
/// </summary>
/// <param name="Saved">The saved views, in the order they were saved.</param>
/// <param name="LastView">The view shown last: <c>Mine</c>, <c>All active</c> or a saved view's name; null: Mine.</param>
public sealed record PullRequestViewSettings(IReadOnlyList<SavedPullRequestView>? Saved = null, string? LastView = null)
{
    public static PullRequestViewSettings Default { get; } = new();

    /// <summary>The saved views (none when the file has none).</summary>
    [JsonIgnore]
    public IReadOnlyList<SavedPullRequestView> Views => Saved ?? [];
}
