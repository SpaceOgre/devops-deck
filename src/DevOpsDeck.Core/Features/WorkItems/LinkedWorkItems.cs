using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Work items by id, for another slice that shows the work items linked to something (a pull request's): part of the
/// slice's public contract. Reads their fields in one batch call (<c>workitemsbatch</c>, 200 ids per call) and their
/// types' states and colours through the same per-type cache as the work item list (<see cref="WorkItemStatesCache"/>,
/// so a type seen in the last day costs nothing). Shown with <see cref="LinkedWorkItemRow"/>.
/// </summary>
public sealed class LinkedWorkItems
{
    private readonly ActiveConnection _connection;
    private readonly WorkItemStatesCache _states;

    /// <param name="connection">The active connection.</param>
    /// <param name="store">The snapshot store that keeps the types' states.</param>
    /// <param name="time">The clock (the states' age).</param>
    public LinkedWorkItems(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _states = WorkItemStatesCache.For(connection, store, time);
    }

    /// <param name="connection">The active connection.</param>
    /// <param name="states">The types' states, shared with what else reads them.</param>
    public LinkedWorkItems(ActiveConnection connection, WorkItemStatesCache states)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _states = states ?? throw new ArgumentNullException(nameof(states));
    }

    /// <summary>
    /// The work items <paramref name="ids"/>, in that order; ids Azure DevOps does not return (deleted, or not readable
    /// with the token) are left out. No request when there are none.
    /// </summary>
    public async Task<IReadOnlyList<LinkedWorkItem>> LoadAsync(IReadOnlyList<int> ids, CancellationToken cancellationToken) =>
        [.. (await LoadWithStatesAsync(ids, cancellationToken)).Select(i => LinkedWorkItem.Create(i.Item, i.Type))];

    /// <summary>The states of <paramref name="type"/> when they are kept already, else null; never a request.</summary>
    public Task<WorkItemTypeStates?> KnownTypeAsync(string type, CancellationToken cancellationToken) => _states.PeekAsync(type, cancellationToken);

    /// <summary>
    /// The work items <paramref name="ids"/> with their types' states and colours (null when they could not be read), in
    /// that order, as <see cref="LoadAsync"/> reads them: for a work item's own tab, whose actions need the states.
    /// </summary>
    public async Task<IReadOnlyList<(WorkItemSnapshot Item, WorkItemTypeStates? Type)>> LoadWithStatesAsync(IReadOnlyList<int> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return [];
        }

        var me = await _connection.GetUserIdAsync(cancellationToken);
        var items = await _connection.WorkItems.GetBatchAsync(ids, WorkItemEnvironmentFields.BatchFields(_connection.Profile), cancellationToken);
        var environments = WorkItemEnvironmentFields.Of(_connection.Profile);
        // Another project's item gets neither this project's environments nor, below, its states and colours.
        var named = await LoadWorkItems.OwnNamesAsync(_connection, items.Select(i => LoadWorkItems.Map(i, me, environments)), cancellationToken);
        var mapped = named
            .Select(i => Own(i) ? i : i with { Deployed = null })
            .ToDictionary(i => i.Id);
        var types = (await _states.ForAsync(mapped.Values.Where(Own).Select(i => i.Type), cancellationToken)).ToDictionary(t => t.Type, StringComparer.OrdinalIgnoreCase);

        return [.. ids.Where(mapped.ContainsKey).Distinct().Select(id => (mapped[id], Own(mapped[id]) ? types.GetValueOrDefault(mapped[id].Type) : null))];

        bool Own(WorkItemSnapshot item) => WorkItemRules.OtherProjectOf(item, _connection.Project) is null;
    }
}

/// <summary>A linked work item as a row shows it: its type's icon in the type's colour, id, title and state.</summary>
/// <param name="Snapshot">The work item (Open in browser takes it: <see cref="OpenWorkItemInBrowser"/>).</param>
/// <param name="IconKey">The type's icon in <c>Icons.axaml</c>.</param>
/// <param name="TypeColour">The type's colour, or null (a neutral icon).</param>
/// <param name="StateColour">The state's colour, or null (then <paramref name="StateStatus"/>).</param>
/// <param name="StateStatus">The state category's status colour.</param>
public sealed record LinkedWorkItem(
    WorkItemSnapshot Snapshot,
    string IconKey,
    HexColour? TypeColour,
    HexColour? StateColour,
    StatusKind StateStatus)
{
    public int Id => Snapshot.Id;

    /// <summary>
    /// The project <paramref name="item"/> is in when the app works with it, else <paramref name="connection"/>, which it was
    /// read with; that one also while the item is not read.
    /// </summary>
    public static ActiveConnection ProjectOf(WorkItemSnapshot? item, ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return item is not null && WorkItemRules.OtherProjectOf(item, connection.Project) is { } other && connection.Beside(other) is { } of ? of : connection;
    }

    /// <summary>
    /// The work item as a link opens it beside (<c>workitem:4102</c>): in its own project when the app works with that one, else
    /// in <paramref name="connection"/>'s, which it was read with.
    /// </summary>
    public Shared.Items.ItemRef RefIn(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return ProjectOf(Snapshot, connection).Item(Shared.Items.ItemKinds.WorkItem, IdText);
    }

    public string IdText => Snapshot.Id.ToString(CultureInfo.InvariantCulture);

    public string Title => Snapshot.Title;

    public string State => Snapshot.State;

    /// <summary>The row's tooltip: type, id and full title, and what a click opens.</summary>
    public string ToolTip => $"{Snapshot.Name}: {Snapshot.Title}. Opens beside; Ctrl+click opens it in the browser.";

    /// <summary>Works out the icon and colours from the type's states (null when they could not be read).</summary>
    public static LinkedWorkItem Create(WorkItemSnapshot item, WorkItemTypeStates? type)
    {
        ArgumentNullException.ThrowIfNull(item);
        var states = type?.States ?? [];
        return new LinkedWorkItem(
            item,
            WorkItemRules.IconKey(item.Type),
            HexColour.Parse(type?.Color),
            WorkItemRules.ColourOf(states, item.State),
            WorkItemRules.Status(WorkItemRules.CategoryOf(states, item.State)));
    }
}
