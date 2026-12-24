using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// One work item beside the selection (kind <see cref="WorkItemsFeature.ItemKind"/>, id the work item id): its content is
/// the home page's own <see cref="WorkItemDetailViewModel"/> with this one item selected, so
/// <see cref="WorkItemDetailView"/> shows it. A read takes the row of my work item list when it holds the item and is
/// shown (no request: sprint, phase and parent as the list has them), else reads it by id through
/// <see cref="LinkedWorkItems"/> (one <c>workitemsbatch</c>, plus a states and a type call when its type was not read in
/// the last day). Then its sprint and phase come from a running list that knows its sprint (mine or the team's), else
/// the iteration's name alone; its parent from a running list that holds it, else one more <c>workitemsbatch</c> for the
/// parent (its type's states from the same cache), else (that read failed) by id.
/// </summary>
public sealed class WorkItemItemTab : ItemTab<WorkItemItemTab.Read>, IWorkItemDetailHost
{
    private readonly LinkedWorkItems _links;
    private readonly TimeProvider _time;
    private WorkItemRowViewModel? _row;
    private IReadOnlyList<WorkItemRowViewModel> _rows = [];

    public WorkItemItemTab(int id, ActiveConnection connection, AppServices services, IItemOpener? opener = null)
        : base(RefOf(id, connection?.ItemProject), services?.Time!, $"Work item {IdText(id)}", IdText(id), KindIcons.WorkItem)
    {
        ArgumentNullException.ThrowIfNull(services);
        Opener = opener;
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Id = id;
        _time = services.Time;
        _links = new LinkedWorkItems(connection, services.Sync.Store, services.Time);
        Detail = new WorkItemDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, () => _rows)
        {
            Services = WorkItemPaneServices.For(connection, services),
        };

        // A tab has no page lifecycle that says when it is hidden: its Environments section takes the deploy targets and
        // the version tags for one answer, then gives them back, so nothing polls for a tab in the background.
        Detail.Environments.ReleasesLeasesWhenDone = true;
        Detail.IsPageVisible = true;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ErrorText))
            {
                Detail.Top.RefreshRead();
            }
        };
        KeepUp(services.Sync.Visibility, () => connection.Http.LastRateLimit, () => services.Actions.IsBusy);
    }

    protected override bool CanChange => _row is not null;

    /// <summary>The work item's id.</summary>
    public int Id { get; }

    public override ActiveConnection Connection { get; }

    /// <summary>
    /// The team's iterations, from a running list: the Sprints view's team list, else the Backlog view's, else my work
    /// items' (each reads the team's iterations); empty when none runs.
    /// </summary>
    public IReadOnlyList<Sprints.Sprint> TeamSprints =>
        TeamWorkItemLists.Peek(Connection)?.TeamSprints is { Count: > 0 } team ? team
        : Sprints.BacklogLists.Peek(Connection)?.Value?.Sprints is { Count: > 0 } backlog ? backlog
        : WorkItemLists.Peek(Connection)?.TeamSprints ?? [];

    public (DateTimeOffset? At, bool Failed) LastRead => (ShownListReadAt, ErrorText is not null);

    /// <summary>Opens the links of this tab's pane beside, right after this tab (the window's navigator); null: in the browser.</summary>
    public IItemOpener? Opener { get; }

    /// <summary>The work item pane's view model, with this item selected once it is read.</summary>
    public WorkItemDetailViewModel Detail { get; }

    public override object Content => Detail;

    protected override bool StartContentAction(string name) => Detail.StartAction(name);

    protected override Task ContentLoaded() => Detail.WhenIdleAsync();

    /// <summary>The item reference of work item <paramref name="id"/>.</summary>
    public static ItemRef RefOf(int id, Guid? project = null) => new(WorkItemsFeature.ItemKind, IdText(id)) { Project = project };

    /// <summary>
    /// After an action on it: this tab reads it again, and every running list that may show it refreshes too (my work
    /// items, the Sprints view's team list, the Backlog view's), so a move from the tab does not leave a page stale.
    /// </summary>
    public void RefreshNow()
    {
        // By id: a list row, also of a list that is not shown and so not refreshed, may be from before the write.
        ReloadItem();
        WorkItemLists.Peek(Connection)?.RefreshNow();
        TeamWorkItemLists.Peek(Connection)?.RefreshNow();
        Sprints.BacklogLists.RefreshShown(Connection);
    }

    protected override Task<Read> ReadAsync(CancellationToken cancellationToken) => ReadAsync(fromLists: true, cancellationToken);

    protected override Task<Read> ReadByIdAsync(CancellationToken cancellationToken) => ReadAsync(fromLists: false, cancellationToken);

    // As a row of the list, not as a row's parent (as Held also takes it).
    protected override IEnumerable<Shared.Sync.ISyncSource> ShownListsHolding() =>
        RunningWorkItems.Of(Connection).Where(r => r.Source.IsInFront && r.List.Items.Any(i => i.Id == Id)).Select(r => r.Source);

    protected override DateTimeOffset? ShownListReadAt => Held().Where(h => h.Shown).Max(h => h.At);

    // The running lists that hold it as an item or a parent: mine, then the team's.
    private List<(RunningWorkItems Row, DateTimeOffset? At, bool Shown)> Held() =>
    [
        .. RunningWorkItems.Of(Connection)
            .Where(r => r.List.Items.Concat(r.List.Parents).Any(i => i.Id == Id) && MayTakeFrom(r.Source, r.FetchedAt))
            .Select(r => (r, r.FetchedAt, r.Source.IsInFront)),
    ];

    // fromLists: a running list's row when one holds the item (no request); false (F5) reads the item by id, the lists
    // still giving its sprint and its parent.
    private async Task<Read> ReadAsync(bool fromLists, CancellationToken cancellationToken)
    {
        var picked = fromLists ? Newest(Held()) : null;
        if (picked is { Row: { IsMine: true, List: var list } } && WorkItemLists.Peek(Connection) is { } lists)
        {
            foreach (var section in lists.Sections)
            {
                if (section.Entries.FirstOrDefault(e => e.Item.Id == Id) is { } entry)
                {
                    var listed = entry.SprintLine is null
                        ? entry
                        : entry with { SprintLine = await SprintLineAsync(entry.Item, RunningWorkItems.Of(Connection), cancellationToken) };
                    return new Read(entry.Item, null, new Listed(listed, section.Sprint, list), FetchedAt: picked.Value.At);
                }
            }
        }

        var known = RunningWorkItems.Of(Connection);
        DateTimeOffset? fetchedAt;
        if ((picked is { } from ? Find([from.Row], Id, Connection.Project) : default) is not ({ } item, var type))
        {
            var read = await _links.LoadWithStatesAsync([Id], cancellationToken);
            if (read.Count != 1)
            {
                throw new AdoApiException(AdoErrorKind.NotFound, $"Azure DevOps returned no work item {IdText(Id)}: it was deleted, or the token cannot read it.");
            }

            (item, type) = read[0];
            fetchedAt = Now;
        }
        else
        {
            fetchedAt = picked!.Value.At;
        }

        var sprint = await SprintLineAsync(item, known, cancellationToken);
        (WorkItemSnapshot? Item, WorkItemTypeStates? Type) parent = default;
        if (item.ParentId is { } parentId)
        {
            parent = Find(known.OrderByDescending(l => l.FetchedAt), parentId, Connection.Project);
            if (parent.Item is null)
            {
                try
                {
                    var read = await _links.LoadWithStatesAsync([parentId], cancellationToken);
                    parent = read.Count == 1 ? read[0] : default;
                }
                catch (AdoApiException)
                {
                    // The parent shows by id; the item itself was read.
                }
            }
        }

        return new Read(item, type, null, sprint, parent.Item, parent.Type, fetchedAt);
    }

    protected override void Apply(Read data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ItemFetchedAt = data.FetchedAt;
        var first = _row is null;
        var row = _row ??= new WorkItemRowViewModel(Id, Connection.ItemProject);
        if (data.Listed is { } listed)
        {
            row.Update(listed.Entry, listed.Sprint, listed.List, Now);
            row.RecordFetch(data.FetchedAt);
        }
        else
        {
            row.UpdateAlone(data.Item, data.Type, Now, data.Sprint, data.Parent, data.ParentType);
            row.RecordFetch(data.FetchedAt);
        }

        if (first)
        {
            _rows = [row];
            Detail.Selected = row;
        }
        else
        {
            Detail.RefreshLinks();
        }

        Name = row.Name;
        Title = row.Title;
        IconKey = row.IconKey;
        IconColour = row.TypeColour;
        Status = row.StateStatus;
    }

    public override Shared.Panes.IPaneLinks? Links => Detail.Links;

    // The same rule as a listed row's pane: the item's own iteration, with the phase when a running list knows the sprint.
    // A tab can open before any page read the team's backlog settings (from a link on Pull requests, say); they are read
    // then (once a connection, 2 requests), only when the line would otherwise show a path that may be the backlog's.
    private async Task<string> SprintLineAsync(
        WorkItemSnapshot item,
        List<RunningWorkItems> known,
        CancellationToken cancellationToken)
    {
        // Another project's iteration is none of this team's sprints, nor its backlog: its own path, and nothing read.
        if (WorkItemRules.OtherProjectOf(item, Connection.Project) is not null)
        {
            return item.IterationPath is { Length: > 0 } own ? WorkItemRules.IterationBelowProject(own) : string.Empty;
        }

        var line = Line(TeamBacklog.Known(Connection));
        if (TeamBacklog.Known(Connection) is null && item.IterationPath is { } path && line == WorkItemRules.IterationBelowProject(path))
        {
            line = Line(await TeamBacklog.TryEnsureAsync(Connection, _time, cancellationToken));
        }

        return line;

        string Line(TeamBacklog? backlog) => WorkItemRules.SprintLine(
            item.IterationPath,
            known.SelectMany(l => l.Sprints),
            [.. known.SelectMany(l => l.List.Sprints).DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase)],
            backlog?.BacklogIterationPath);
    }

    internal static (WorkItemSnapshot? Item, WorkItemTypeStates? Type) Find(
        IEnumerable<RunningWorkItems> known,
        int id,
        string project)
    {
        foreach (var list in known.Select(k => k.List))
        {
            if (list.Items.Concat(list.Parents).FirstOrDefault(i => i.Id == id) is { } item)
            {
                // A list holds another project's item only as a parent: none of this project's states or colours for it.
                return (item, WorkItemRules.TypeOfOwn(list, item, project));
            }
        }

        return default;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            Detail.Dispose();
        }

        base.Dispose(disposing);
    }

    private static string IdText(int id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>What one read gives.</summary>
    /// <param name="Item">The work item.</param>
    /// <param name="Type">Its type's states and colour when read by id (null when they could not be read, or listed).</param>
    /// <param name="Listed">Its place in my work item list when that holds it, else null.</param>
    /// <param name="Sprint">Its Sprint line when not listed (<see cref="WorkItemRules.SprintLine"/>), else null.</param>
    /// <param name="Parent">Its parent when a running list holds it or it was read, else null.</param>
    /// <param name="ParentType">The parent's type's states and colour, when known.</param>
    /// <param name="FetchedAt">When the source fetched this item.</param>
    public sealed record Read(
        WorkItemSnapshot Item,
        WorkItemTypeStates? Type,
        Listed? Listed,
        string? Sprint = null,
        WorkItemSnapshot? Parent = null,
        WorkItemTypeStates? ParentType = null,
        DateTimeOffset? FetchedAt = null);

    /// <summary>A work item as my list holds it: its row entry, sprint and the list (states, colours, parents).</summary>
    public sealed record Listed(WorkItemEntry Entry, Features.Sprints.SprintInPhase Sprint, WorkItemList List);
}
