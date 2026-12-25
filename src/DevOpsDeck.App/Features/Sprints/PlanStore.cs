using System.Globalization;
using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// What the Plan view keeps until the app closes: the draft, which side shows what and which stories are open. One per
/// project, apart from the page, so a change of page, view or profile leaves it, and so does a look at another project; it
/// goes with its project, or when that gets another team. Never written to disk.
/// </summary>
public sealed class PlanStore : IUnsentDraft
{
    private static readonly ConditionalWeakTable<AppServices, Dictionary<ProjectKey, PlanStore>> _stores = [];

    private readonly ConnectionService _connections;
    private ActiveConnection _owner;

    private PlanStore(ConnectionService connections, ActiveConnection owner)
    {
        _connections = connections;
        _owner = owner;
    }

    public PlanDraft Draft { get; } = new();

    public string? LeftKey { get; set; }

    public string? RightKey { get; set; }

    public HashSet<int> OpenStories { get; } = [];

    /// <summary>What the last send said, until it is dismissed.</summary>
    public string? Report { get; set; }

    public string? Unsent => Draft.IsEmpty ? null
        : _connections.Projects.Count > 1 ? $"{_owner.Project}: {BarText(Draft.Count)}"
        : BarText(Draft.Count);

    public string Noun => "plan";

    public string? PageKey => SprintsFeature.PageKey;

    public string? ShowAction => SprintsViewModel.ViewAction + "plan";

    public Guid? ProjectId => _owner.ProjectId;

    /// <summary>What is planned in the project of <paramref name="connection"/>, for its team: a plan made for another team of it is dropped.</summary>
    public static PlanStore For(AppServices services, ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connection);
        var stores = _stores.GetValue(services, _ => []);
        if (!stores.TryGetValue(connection.Key, out var store))
        {
            store = stores[connection.Key] = new PlanStore(services.Connection, connection);
            services.Drafts.Add(store);
        }

        if (store._owner.TeamId != connection.TeamId)
        {
            store.Clear();
        }

        store._owner = connection;
        return store;
    }

    /// <summary><c>4 stories moved, nothing sent yet</c>.</summary>
    public static string BarText(int count) => count == 1
        ? "1 story moved, nothing sent yet"
        : $"{count.ToString(CultureInfo.InvariantCulture)} stories moved, nothing sent yet";

    public bool BelongsTo(Uri organization, Guid projectId, Guid teamId) => IsOf(organization, projectId) && _owner.TeamId == teamId;

    public string? UnsentIn(Uri organization, Guid projectId) => IsOf(organization, projectId) ? Unsent : null;

    public void DiscardIn(Uri organization, Guid projectId)
    {
        if (IsOf(organization, projectId))
        {
            Clear();
        }
    }

    public void Discard() => Draft.Clear();

    public string? PlannedFor(ActiveConnection project, int workItemId) => !IsOf(project) || Draft.Find(workItemId) is not { } item ? null
        : item.IsMove ? $"moving to {item.Target.Words}"
        : $"placed anew in {item.Target.Words}";

    public void Remove(ActiveConnection project, int workItemId)
    {
        if (IsOf(project))
        {
            Draft.Remove(workItemId);
        }
    }

    private void Clear()
    {
        Discard();
        LeftKey = RightKey = Report = null;
        OpenStories.Clear();
    }

    private bool IsOf(ActiveConnection project) => project.Key == _owner.Key;

    private bool IsOf(Uri organization, Guid projectId) => _owner.Organization.BaseUri == organization && _owner.ProjectId == projectId;
}
