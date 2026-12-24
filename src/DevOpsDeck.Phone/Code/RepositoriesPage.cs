using System.Globalization;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Lists;

namespace DevOpsDeck.Phone.Code;

/// <summary>A repository of the project.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="DefaultBranch">Its default branch (<c>main</c>), or empty: a repository nothing was pushed to has none.</param>
public sealed record CodeRepository(Guid Id, string Name, string DefaultBranch);

/// <summary>A repository that was opened on this phone, and the branch it was left on. All that is kept of any code.</summary>
public sealed record RecentRepository(Guid Id, string Name, string Branch);

/// <summary>
/// The Code place: the project's repositories, those opened recently first. One request, sent when the place is shown and
/// what it shows is due. Only the recent ones are kept on the phone.
/// </summary>
public sealed class RepositoriesPage
{
    /// <summary>How many repositories "Opened recently" has.</summary>
    public const int MaxRecent = 5;

    private readonly ActiveConnection _connection;
    private readonly PhoneLists _lists;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly Dictionary<Guid, string> _found = [];
    private Task? _reading;
    private bool _isStopped;

    internal RepositoriesPage(ActiveConnection connection, PhoneLists lists, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection;
        _lists = lists;
        _store = store;
        _time = time;
        Stops = new(time);
        All = Stops.New<IReadOnlyList<CodeRepository>>(ReadSubject.Repositories);
        All.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>Every repository that is not disabled, by name.</summary>
    public Load<IReadOnlyList<CodeRepository>> All { get; }

    /// <summary>The ones opened on this phone, the last first.</summary>
    public IReadOnlyList<RecentRepository> Recent { get; private set; } = [];

    /// <summary>What the names are filtered by.</summary>
    public string Filter { get; private set; } = string.Empty;

    /// <summary>The recent ones while there is no filter: with one, every match is in <see cref="Shown"/> once.</summary>
    public IReadOnlyList<RecentRepository> ShownRecent => Filter.Trim().Length == 0 ? Recent : [];

    /// <summary>The repositories that match the filter.</summary>
    public IReadOnlyList<CodeRepository> Shown => [.. (All.Value ?? []).Where(r => r.Name.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase))];

    /// <summary>The line under the title: how many there are, and when they were read.</summary>
    public PlaceLine Line => new(
        All.Value is not { } all ? null : all.Count == 1 ? "1 repository" : string.Create(CultureInfo.InvariantCulture, $"{all.Count} repositories"),
        All is { Value: null, IsReading: false, Trouble: not null } ? "Not read" : PlaceLine.ReadText(All.ReadAt, All.IsReading, _time));

    public Trouble? Trouble => All.Trouble ?? (All is { Value: null, IsReading: false } ? Stops.Current : null);

    /// <summary>What keeps all reads of code from being sent, whichever of them was told.</summary>
    internal CodeStops Stops { get; }

    /// <summary>The last write of the recent ones, for the tests.</summary>
    internal Task Saving { get; private set; } = Task.CompletedTask;

    private string StoreKey => $"phone/code-recent/{_connection.ProjectId:N}";

    public void Show(string filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter != Filter)
        {
            Filter = filter;
            Changed?.Invoke();
        }
    }

    /// <summary>The recent ones the phone kept.</summary>
    public async Task ShowStoredAsync()
    {
        if (await _store.GetAsync(_connection.CacheKey, StoreKey, CodeJsonContext.Default.IReadOnlyListRecentRepository) is { } stored && Recent.Count == 0)
        {
            Recent = [.. stored.Value.Take(MaxRecent)];
            Changed?.Invoke();
        }
    }

    /// <summary>Reads the repositories when they are due.</summary>
    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads them again (pulled down).</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    /// <summary>A repository's name, as far as it is known.</summary>
    public string? NameOf(Guid id) => All.Value?.FirstOrDefault(r => r.Id == id)?.Name ?? Recent.FirstOrDefault(r => r.Id == id)?.Name ?? _found.GetValueOrDefault(id);

    /// <summary>A repository's default branch; empty when it has none, null while that is not known.</summary>
    public string? DefaultBranchOf(Guid id) => All.Value?.FirstOrDefault(r => r.Id == id)?.DefaultBranch;

    /// <summary>The id of the repository with a name, or null: none by that name, or none is known yet.</summary>
    internal Guid? IdOf(string name) =>
        (All.Value?.Select(r => (r.Id, r.Name)) ?? Recent.Select(r => (r.Id, r.Name)))
            .Where(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
            .Select(r => (Guid?)r.Id)
            .FirstOrDefault();

    /// <summary>A search named this repository, so it need not be asked for.</summary>
    internal void Found(Guid id, string name) => _found[id] = name;

    /// <summary>Something of it was read, so it is the last one opened.</summary>
    internal void Opened(Guid id, string branch)
    {
        if (_isStopped || NameOf(id) is not { } name || Recent is [var last, ..] && last == new RecentRepository(id, name, branch))
        {
            return;
        }

        Keep([new(id, name, branch), .. Recent.Where(r => r.Id != id).Take(MaxRecent - 1)]);
    }

    internal void Stop()
    {
        _isStopped = true;
        All.Stop();
    }

    private void Keep(IReadOnlyList<RecentRepository> recent)
    {
        Recent = recent;
        Saving = SaveAsync(Saving);
        Changed?.Invoke();

        // One after the other, so that the last one written is the last one opened.
        async Task SaveAsync(Task before)
        {
            await before;
            if (!_isStopped)
            {
                await _store.SetAsync(_connection.CacheKey, StoreKey, recent, _time.GetUtcNow(), CodeJsonContext.Default.IReadOnlyListRecentRepository);
            }
        }
    }

    private Task ReadAsync(bool pulled)
    {
        if (_reading is { IsCompleted: false } running)
        {
            return running;
        }

        return _isStopped || !pulled && (!All.IsDue || Stops.Current is not null) ? Task.CompletedTask : _reading = RunAsync();

        async Task RunAsync()
        {
            var isRead = await All.RunAsync(async ct =>
            {
                var read = await ProjectRepositories.For(_connection, _time).ReadAsync(ct);
                return [.. read
                    .Where(r => r.IsDisabled != true && r.Name is { Length: > 0 })
                    .Select(r => new CodeRepository(r.Id, r.Name!, GitRefs.Branch(r.DefaultBranch) ?? string.Empty))
                    .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
            });
            if (_isStopped)
            {
                return;
            }

            if (!isRead)
            {
                // The pull requests were told the same beside work items that were read: it is the scope, not the token.
                if (_lists.ToReview.Trouble is { Kind: TroubleKind.MissingScope })
                {
                    All.TokenWorks();
                }

                return;
            }

            // Renamed ones by their name of now; what is gone or disabled cannot be opened any more.
            IReadOnlyList<RecentRepository> recent = [.. Recent
                .Select(r => All.Value!.FirstOrDefault(a => a.Id == r.Id) is { } now ? r with { Name = now.Name } : null)
                .OfType<RecentRepository>()];
            if (!recent.SequenceEqual(Recent))
            {
                Keep(recent);
            }
        }
    }
}

/// <summary>
/// Being told to wait, or that the token is refused, is about every read of code: whichever was told, none is sent by
/// itself until the time is over. Pulling down still asks.
/// </summary>
internal sealed class CodeStops(TimeProvider time)
{
    private Trouble? _trouble;

    internal Trouble? Current => _trouble?.StopsReading(time) == true ? _trouble : null;

    internal Load<T> New<T>(ReadSubject subject)
        where T : class
    {
        var load = new Load<T>(subject, time);
        load.Changed += () =>
        {
            if (load.IsReading)
            {
                return;
            }

            if (load.Trouble is not { } trouble)
            {
                _trouble = load.Value is null ? _trouble : null;
            }
            else if (trouble.StopsReading(time))
            {
                _trouble = trouble;
            }
            else if (trouble.Kind == TroubleKind.MissingScope)
            {
                _trouble = null;
            }
        };
        return load;
    }
}

[JsonSerializable(typeof(IReadOnlyList<RecentRepository>))]
internal sealed partial class CodeJsonContext : JsonSerializerContext;
