using System.Globalization;
using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// What the Plan view keeps until the app closes: the draft, which side shows what and which stories are open. One per
/// app, apart from the page, so a change of page, view or profile leaves it; a new connection or project drops it. Never
/// written to disk.
/// </summary>
public sealed class PlanStore : IUnsentDraft
{
    private static readonly ConditionalWeakTable<AppServices, PlanStore> _stores = [];

    private (Uri Organization, Guid Project, Guid Team)? _owner;

    private PlanStore()
    {
    }

    public PlanDraft Draft { get; } = new();

    public string? LeftKey { get; set; }

    public string? RightKey { get; set; }

    public HashSet<int> OpenStories { get; } = [];

    /// <summary>What the last send said, until it is dismissed.</summary>
    public string? Report { get; set; }

    public string? Unsent => Draft.IsEmpty ? null : BarText(Draft.Count);

    public string Noun => "plan";

    public string? PageKey => SprintsFeature.PageKey;

    public string? ShowAction => SprintsViewModel.ViewAction + "plan";

    public static PlanStore For(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return _stores.GetValue(services, s =>
        {
            var store = new PlanStore();
            s.Drafts.Add(store);
            return store;
        });
    }

    /// <summary><c>4 stories moved, nothing sent yet</c>.</summary>
    public static string BarText(int count) => count == 1
        ? "1 story moved, nothing sent yet"
        : $"{count.ToString(CultureInfo.InvariantCulture)} stories moved, nothing sent yet";

    /// <summary>The draft for <paramref name="connection"/>: one made for another project or team is dropped.</summary>
    public PlanDraft Use(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (_owner is not null && !BelongsTo(connection.Organization.BaseUri, connection.ProjectId, connection.TeamId))
        {
            Discard();
            LeftKey = RightKey = Report = null;
            OpenStories.Clear();
        }

        _owner = (connection.Organization.BaseUri, connection.ProjectId, connection.TeamId);
        return Draft;
    }

    public bool BelongsTo(Uri organization, Guid projectId, Guid teamId) =>
        _owner is { } owner && owner.Organization == organization && owner.Project == projectId && owner.Team == teamId;

    public void Discard() => Draft.Clear();

    public string? PlannedFor(int workItemId) => Draft.Find(workItemId) is not { } item ? null
        : item.IsMove ? $"moving to {item.Target.Words}"
        : $"placed anew in {item.Target.Words}";

    public void Remove(int workItemId) => Draft.Remove(workItemId);
}
