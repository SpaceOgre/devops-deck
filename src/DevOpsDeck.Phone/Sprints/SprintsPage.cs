using System.Globalization;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Sprints;

/// <summary>A row of the Sprints place.</summary>
/// <param name="Item">The work item.</param>
/// <param name="Kind">A story, a task or bug under one, or one that stands alone.</param>
/// <param name="IsContext">A story that is there only for what is under it: it is in another sprint, or does not match.</param>
/// <param name="Person">Who has it, or null.</param>
/// <param name="Progress">A story's <c>1/3 done</c>, of all that is under it, also in other sprints; null when that is not known.</param>
/// <param name="Note">Where it is, when that is not what is shown, or null.</param>
public sealed record SprintRow(WorkItemRow Item, WorkItemRowKind Kind, bool IsContext, PersonKey? Person, string? Progress, string? Note);

/// <summary>
/// The Sprints place: one sprint's stories with their tasks and bugs, or the backlog's. What is in it, its order and what
/// a filter keeps are the desktop's rules. The current sprints are read together, any other sprint and the backlog when
/// they are chosen; only the current ones are kept on the phone.
/// </summary>
public sealed class SprintsPage
{
    private const string CurrentKey = "current";
    private const string BacklogKey = "backlog";

    private readonly ActiveConnection _connection;
    private readonly PhoneLists _lists;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly LinkedWorkItems _reader;
    private readonly Dictionary<string, Load<SprintItems>> _loads = [];
    private readonly Dictionary<string, Task> _reading = [];
    private bool _isStopped;

    // A sprint's id or the backlog's key; null until the person chose: then it is what is current that day.
    private string? _chosen;
    private (object?[] From, IReadOnlyList<SprintRow> Rows)? _rows;

    internal SprintsPage(ActiveConnection connection, PhoneLists lists, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection;
        _lists = lists;
        _store = store;
        _time = time;
        _reader = new LinkedWorkItems(connection, lists.States);
    }

    public event Action? Changed;

    /// <summary>Every sprint of the team, as far as they were read.</summary>
    public IReadOnlyList<Sprint> Sprints { get; private set; } = [];

    public DateOnly Today => SprintPhaseRules.Today(_time);

    public bool IsBacklog => _chosen == BacklogKey;

    /// <summary>The sprint shown; null for the backlog, before any was read, and for a team without a sprint that has dates.</summary>
    public Sprint? Sprint => IsBacklog ? null : Sprints.FirstOrDefault(s => IdOf(s) == _chosen) ?? SprintWords.First(Sprints, Today);

    /// <summary>What is shown: the sprint's name, or the backlog.</summary>
    public string Title => IsBacklog ? "Backlog" : Sprint?.Name ?? "Sprints";

    /// <summary>The line under the title: where the sprint is, or how much the backlog holds, and when it was read.</summary>
    public PlaceLine Line => new(
        Sprint is { } sprint ? SprintWords.Line(sprint, Today) : IsBacklog ? BacklogCount ?? "What is in no sprint" : null,
        PlaceLine.ReadText(Shown.ReadAt, Shown.IsReading, _time));

    /// <summary>What is read for what is shown.</summary>
    public Load<SprintItems> Shown => LoadOf(Key);

    /// <summary>What went wrong with what is shown; or with another sprint, when that keeps this one from being read.</summary>
    public Trouble? Trouble => Shown.Trouble ?? (Shown is { Value: null, IsReading: false } ? Stops : null);

    /// <summary>Everyone's work, or mine with the stories it belongs to.</summary>
    public SprintsScope Scope { get; private set; }

    public SprintFilter Filter { get; private set; } = SprintFilter.None;

    /// <summary>How many stories the backlog has, when it was read (<c>18 stories</c>), else null.</summary>
    public string? BacklogCount
    {
        get
        {
            if (LoadOf(BacklogKey).Value?.Backlog is not { } backlog)
            {
                return null;
            }

            var count = InBacklog(backlog, null).Count(e => e.Kind == WorkItemRowKind.Story);
            var stories = count == 1 ? "1 story" : $"{count.ToString(CultureInfo.InvariantCulture)} stories";
            return backlog.MayHaveMore ? $"more than {stories}" : stories;
        }
    }

    /// <summary>The rows of what is shown, by the scope and the filter; none before it was read.</summary>
    public IReadOnlyList<SprintRow> Rows
    {
        get
        {
            object?[] from = [Shown.Value, Sprint, Scope, Filter];
            if (_rows is not { } known || !known.From.SequenceEqual(from))
            {
                _rows = known = (from, Shown.Value is { } items ? RowsOf(items) : []);
            }

            return known.Rows;
        }
    }

    /// <summary>What the filter offers: what the items shown have.</summary>
    public SprintFilterChoices Choices => SprintFilterRules.Choices(
        Shown.Value?.List is { } list ? list with { Items = [.. list.Items.Where(IsShownHere)] } : null, []);

    /// <summary>More items exist than one read brings.</summary>
    public bool MayHaveMore => Shown.Value is { List.MayHaveMore: true };

    /// <summary>The team's backlog iteration, when it is known.</summary>
    internal string? BacklogPath => Read.Select(i => i.BacklogPath).FirstOrDefault(p => p is not null);

    // The current sprints are one read. Before any sprint is known, that read says which they are.
    private string Key => IsBacklog ? BacklogKey
        : Sprint is not { } sprint || FirstRead(Sprints).Contains(sprint.Path, StringComparer.OrdinalIgnoreCase) ? CurrentKey
        : IdOf(sprint);

    private string StoreKey => $"phone/sprints/{_connection.ProjectId:N}/{_connection.TeamId:N}";

    /// <summary>What is read first when the place is shown.</summary>
    internal ILoad Now => LoadOf(CurrentKey);

    // Whichever sprint was refused or told to wait, the others wait too.
    private Trouble? Stops => _loads.Values.Select(l => l.Trouble).FirstOrDefault(t => t?.StopsReading(_time) == true);

    private IEnumerable<SprintItems> Read => _loads.Values.Select(l => l.Value).OfType<SprintItems>();

    public void Choose(Sprint sprint)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        ChooseKey(IdOf(sprint));
    }

    public void ChooseBacklog() => ChooseKey(BacklogKey);

    public void Show(SprintsScope scope)
    {
        Scope = scope;
        Changed?.Invoke();
    }

    public void Show(SprintFilter filter)
    {
        Filter = filter ?? throw new ArgumentNullException(nameof(filter));
        Changed?.Invoke();
    }

    /// <summary>Shows what the phone kept of the current sprints, until something is read.</summary>
    public async Task ShowStoredAsync()
    {
        if (await _store.GetAsync(_connection.CacheKey, StoreKey, SprintsJsonContext.Default.SprintItems) is { } stored && !_isStopped)
        {
            if (Sprints.Count == 0)
            {
                Sprints = stored.Value.List.Sprints;
            }

            // Kept before this sprint began: it says nothing about it.
            if (Sprint is not { } sprint || stored.Value.Holds(sprint.Path))
            {
                LoadOf(CurrentKey).Show(stored.Value, stored.FetchedAt);
            }
        }
    }

    /// <summary>Reads what is shown when it is due, however often it is asked: every tap on the place asks.</summary>
    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads it again (pulled down).</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    /// <summary>Whether <paramref name="type"/> is a story to this team, as far as its backlog levels were read; else by its name.</summary>
    internal bool IsStory(string type) => Read.FirstOrDefault(i => i.StoryTypes is not null)?.IsStory(type) ?? WorkItemRules.IsStory(type);

    /// <summary>What is known of a work item from what was read here, or null.</summary>
    internal WorkItemRow? Find(int id) => Read
        .Select(i => i.List.Items.Concat(i.List.Parents).FirstOrDefault(w => w.Id == id) is { } item ? RowOf(i.List, item) : null)
        .FirstOrDefault(r => r is not null);

    /// <summary>Every work item read here, each once.</summary>
    internal IEnumerable<WorkItemRow> All() => Read
        .SelectMany(i => i.List.Items.Concat(i.List.Parents).Select(w => RowOf(i.List, w)))
        .DistinctBy(r => r.Id);

    /// <summary>The state of a work item was changed: to what, or null when that is not known.</summary>
    internal void Outdate(ChangedState? now)
    {
        foreach (var load in _loads.Values)
        {
            load.Outdate(now is null ? null : now.In);
        }
    }

    internal void Stop()
    {
        _isStopped = true;
        foreach (var load in _loads.Values)
        {
            load.Stop();
        }
    }

    private static string IdOf(Sprint sprint) => sprint.Id.ToString("N", CultureInfo.InvariantCulture);

    // A parent may be of another project, whose states and colours are not this one's.
    private WorkItemRow RowOf(WorkItemList list, WorkItemSnapshot item) =>
        WorkItemRow.Of(LinkedWorkItem.Create(item, WorkItemRules.TypeOfOwn(list, item, _connection.Project)));

    /// <summary>Who has a work item, or null.</summary>
    internal static PersonKey? PersonOf(WorkItemSnapshot item) => item.AssignedTo is { Length: > 0 } name
        ? new PersonKey(item.AssignedToId?.ToString("D"), name, Descriptor: item.AssignedToDescriptor)
        : null;

    private IReadOnlyList<string> FirstRead(IReadOnlyList<Sprint> sprints) =>
        SprintWords.Current(sprints, Today) is { Count: > 0 } current ? [.. current.Select(s => s.Sprint.Path).Distinct(StringComparer.OrdinalIgnoreCase)]
        : SprintWords.First(sprints, Today) is { } first ? [first.Path]
        : [];

    // Another sprint has other people and types: a filter for one of them would show it empty.
    private void ChooseKey(string key)
    {
        if (_chosen != key)
        {
            _chosen = key;
            Show(SprintFilter.None);
        }
    }

    private Load<SprintItems> LoadOf(string key)
    {
        if (!_loads.TryGetValue(key, out var load))
        {
            _loads[key] = load = new(ReadSubject.WorkItems, _time);
            load.Changed += () => Changed?.Invoke();
        }

        return load;
    }

    private Task ReadAsync(bool pulled)
    {
        var (key, sprint) = (Key, Sprint);
        var load = LoadOf(key);
        if (_reading.TryGetValue(key, out var running) && !running.IsCompleted)
        {
            return running;
        }

        // A sprint has begun since: what was read then would show it empty.
        if (key == CurrentKey && load.Value is { } before && sprint is not null && !before.Holds(sprint.Path))
        {
            load.Clear();
        }

        var waits = !pulled && (!load.IsDueOrStored || Stops is not null);
        return _isStopped || waits ? Task.CompletedTask : _reading[key] = RunAsync();

        async Task RunAsync()
        {
            var isRead = await load.RunAsync(ct => key switch
            {
                CurrentKey => ReadCurrentAsync(ct),
                BacklogKey => ReadBacklogAsync(ct),
                _ => ReadSprintsAsync(Sprints, [sprint!.Path], ct),
            });
            if (_isStopped)
            {
                return;
            }

            if (!isRead)
            {
                // My work was told the same beside lists that were read: it is the scope, not the token.
                if (_lists.WorkItems.Trouble is { Kind: TroubleKind.MissingScope })
                {
                    load.TokenWorks();
                }
            }
            else if (key is CurrentKey or BacklogKey && load is { Value: { } value, ReadAt: { } at })
            {
                // Both read the team's sprints. Any other sprint is read with those that were known.
                Sprints = value.List.Sprints;
                Changed?.Invoke();
                if (key == BacklogKey)
                {
                    return;
                }

                await _store.SetAsync(_connection.CacheKey, StoreKey, value.ToStore(), at, SprintsJsonContext.Default.SprintItems);
            }
        }
    }

    private async Task<SprintItems> ReadCurrentAsync(CancellationToken cancellationToken)
    {
        var sprints = await LoadSprints.RunAsync(_connection, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return await ReadSprintsAsync(sprints, FirstRead(sprints), cancellationToken);
    }

    private async Task<SprintItems> ReadSprintsAsync(IReadOnlyList<Sprint> sprints, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var list = await LoadWorkItems.RunTeamInAsync(_connection, _lists.States, _time, sprints, paths, cancellationToken);
        var team = TeamBacklog.Known(_connection);
        var items = new SprintItems(list, team?.RequirementTypes, team?.BacklogIterationPath, paths);
        return items with { Elsewhere = await ReadElsewhereAsync(items, cancellationToken) };
    }

    // A story's tasks may be in other sprints: without them "1/1 done" here would be "1 of 3 done" on its own page.
    private async Task<WorkItemList?> ReadElsewhereAsync(SprintItems items, CancellationToken cancellationToken)
    {
        var stories = items.List.Items.Concat(items.List.Parents).Where(i => items.IsStory(i.Type)).Select(i => i.Id).Distinct().ToList();
        if (stories.Count == 0)
        {
            return WorkItemList.Empty;
        }

        try
        {
            var ids = await _connection.WorkItems.QueryIdsAsync(
                _connection.Project, LoadBacklog.ChildrenWiql(stories), LoadBacklog.MaxChildren + 1, cancellationToken);
            if (ids.Count > LoadBacklog.MaxChildren)
            {
                return null;
            }

            var read = await _reader.LoadWithStatesAsync([.. ids.Except(items.List.Items.Select(i => i.Id))], cancellationToken);
            return new WorkItemList([], [.. read.Select(r => r.Item)], [], [.. read.Select(r => r.Type).OfType<WorkItemTypeStates>().DistinctBy(t => t.Type)]);
        }
        catch (AdoApiException ex) when (!Trouble.Of(ex, ReadSubject.WorkItems, _time).StopsReading(_time))
        {
            // The sprint is there. Only the counts are not known.
            return null;
        }
    }

    private async Task<SprintItems> ReadBacklogAsync(CancellationToken cancellationToken)
    {
        var backlog = await LoadBacklog.RunAsync(_connection, _lists.States, _time, cancellationToken, withSprints: false);
        return new SprintItems(
            backlog.AsWorkItems with { MayHaveMore = backlog.MayHaveMore || backlog.ChildrenMayHaveMore },
            backlog.Backlog.RequirementTypes,
            backlog.Backlog.BacklogIterationPath,
            [])
        {
            Backlog = backlog,
            Elsewhere = backlog.ChildrenMayHaveMore ? null : WorkItemList.Empty,
        };
    }

    private bool IsShownHere(WorkItemSnapshot item) =>
        IsBacklog || Sprint is { } sprint && string.Equals(item.IterationPath, sprint.Path, StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<WorkItemEntry> InBacklog(BacklogList backlog, Func<WorkItemSnapshot, bool>? include) =>
        BacklogRules.Group(backlog, Today, SprintRhythm.None, include).First(s => s.IsBacklog).Entries;

    private List<SprintRow> RowsOf(SprintItems items)
    {
        // No choice at all leaves nothing out: then no story is there only for what is under it, either.
        Func<WorkItemSnapshot, bool>? include = Filter.IsEmpty && Scope == SprintsScope.Everyone ? null : item => SprintFilterRules.Matches(Filter, Scope, item);
        IReadOnlyList<WorkItemEntry> entries;
        if (items.Backlog is { } backlog)
        {
            entries = InBacklog(backlog, include);
        }
        else if (Sprint is { } sprint)
        {
            // The rule looks at the sprint itself only, not at its dates.
            var shown = new SprintInPhase(sprint, null, default, default, default, 0);
            entries = WorkItemRules.Group(items.List, [shown], include, items.BacklogPath, items.IsStory)[0].Entries;
        }
        else
        {
            return [];
        }

        var counted = items.Counted;
        return [.. entries.Select(e => new SprintRow(
            RowOf(items.List, e.Item),
            e.Kind,
            e.IsContext || e.StorySprint is not null,
            PersonOf(e.Item),
            e.Kind == WorkItemRowKind.Story && counted is not null && WorkItemRules.OtherProjectOf(e.Item, _connection.Project) is null ? WorkItemRules.Progress(counted, e.Item.Id)?.Text : null,
            e.StorySprint is { } other ? $"Story in {other}"
                : e.Kind == WorkItemRowKind.Story && items.Backlog is { } read ? BacklogRules.IterationNote(e.Item, read.Backlog)
                : null))];
    }
}
