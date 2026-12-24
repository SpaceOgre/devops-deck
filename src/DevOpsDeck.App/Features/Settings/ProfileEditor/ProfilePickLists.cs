using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>What one read of a pick list gave: its options, and why it failed (a safe message) when it did.</summary>
/// <param name="Options">The options; what was known before when a read failed and kept it (the pipelines).</param>
/// <param name="Failure">Why the read failed, or null.</param>
public sealed record PickLoad(IReadOnlyList<PickOption> Options, string? Failure = null);

/// <summary>Where the profile editor's pick lists come from: reads only, each on the organisation's own host.</summary>
public interface IProfileLookupSource
{
    /// <summary>The project's pipelines: the Pipelines slice's cached Definitions list (name shown, id stored).</summary>
    Task<PickLoad> PipelinesAsync(CancellationToken cancellationToken);

    /// <summary>The project's repositories (Repositories - List), by name.</summary>
    Task<PickLoad> RepositoriesAsync(CancellationToken cancellationToken);

    /// <summary>The project's work item fields (Fields - List), by reference name; read-only ones left out.</summary>
    Task<PickLoad> WorkItemFieldsAsync(CancellationToken cancellationToken);

    /// <summary>The stages seen in the deploy targets' runs the app already stored (no request); scoped by pipeline id.</summary>
    Task<PickLoad> StagesAsync(CancellationToken cancellationToken);

    /// <summary>The statuses on the pull requests read so far (no request), or null when none are kept.</summary>
    PostedStatuses? Posted => null;
}

/// <summary>
/// The pick lists' reads for one connection (<see cref="IProfileLookupSource"/>). Each is one request at most: the
/// pipelines through <see cref="PipelineDefinitions"/> (its snapshot, used for a day: no request while fresh), the
/// repositories through <see cref="ProjectRepositories"/> (none while read in the last minutes), the fields <c>GET {project}/_apis/wit/fields</c>; the stages
/// read only the Deployments core's stored snapshot. A failure is the client's safe message (already logged by its
/// failure hook); nothing else is logged.
/// </summary>
public sealed class AdoProfileLookupSource(ActiveConnection connection, SyncEngine sync) : IProfileLookupSource
{
    private readonly ActiveConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    private readonly SyncEngine _sync = sync ?? throw new ArgumentNullException(nameof(sync));

    public PostedStatuses Posted { get; } = PostedStatuses.For(connection);

    public async Task<PickLoad> PipelinesAsync(CancellationToken cancellationToken)
    {
        var definitions = PipelineDefinitions.For(_connection, _sync);
        var known = await definitions.GetAsync([], cancellationToken);
        return new PickLoad(
            [.. known.Select(d => new PickOption(d.Id.ToString(CultureInfo.InvariantCulture), d.Name, $"#{d.Id.ToString(CultureInfo.InvariantCulture)}"))],
            definitions.LastFailure);
    }

    public async Task<PickLoad> RepositoriesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var repositories = await ProjectRepositories.For(_connection, _sync.Time).GetAsync(cancellationToken);
            return new PickLoad(
            [
                .. repositories
                    .Where(r => !string.IsNullOrWhiteSpace(r.Name))
                    .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(r => new PickOption(r.Name!, r.Name!)),
            ]);
        }
        catch (AdoApiException ex)
        {
            return new PickLoad([], ex.Message);
        }
    }

    public async Task<PickLoad> WorkItemFieldsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var fields = await _connection.WorkItems.ListFieldsAsync(_connection.Project, cancellationToken);
            return new PickLoad(
            [
                .. fields
                    .Where(f => !string.IsNullOrWhiteSpace(f.ReferenceName) && f.ReadOnly != true)
                    .DistinctBy(f => f.ReferenceName, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(f => f.ReferenceName!.StartsWith("Custom.", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ThenBy(f => f.ReferenceName, StringComparer.OrdinalIgnoreCase)
                    .Select(f => new PickOption(f.ReferenceName!, f.ReferenceName!, Describe(f.Name, f.Type))),
            ]);
        }
        catch (AdoApiException ex)
        {
            return new PickLoad([], ex.Message);
        }
    }

    public async Task<PickLoad> StagesAsync(CancellationToken cancellationToken)
    {
        var seen = await DeploymentStagesSeen.ReadAsync(_connection, _sync.Store, cancellationToken);
        return new PickLoad(
        [
            .. seen.Select(s => new PickOption(
                s.Identifier,
                s.Identifier,
                string.Equals(s.Name, s.Identifier, StringComparison.OrdinalIgnoreCase) ? $"#{s.Pipeline.ToString(CultureInfo.InvariantCulture)}" : $"{s.Name} · #{s.Pipeline.ToString(CultureInfo.InvariantCulture)}",
                s.Pipeline.ToString(CultureInfo.InvariantCulture))),
        ]);
    }

    private static string? Describe(string? name, string? type) =>
        (name, type) switch
        {
            ({ Length: > 0 } n, { Length: > 0 } t) => $"{n} · {t}",
            ({ Length: > 0 } n, _) => n,
            _ => type,
        };
}

/// <summary>
/// One pick list of the profile editor (the pipelines, the repositories, the work item fields or the stages seen): read
/// once per session when a form that needs it opens (<see cref="LoadForForm"/>), never at start-up or in a list
/// refresh, and kept; a failed read is tried again only the next time such a form opens (never when a field's list opens or
/// as it is typed in: <see cref="EnsureLoaded"/>). A list that may fill later without a request (the stages seen, once
/// the Deployments page has read) is read again on a form's opening while it is empty. A failure is one quiet line under
/// each field that uses it (<see cref="Note"/>), and typing still works. No Avalonia types.
/// </summary>
public sealed partial class PickList : ObservableObject
{
    private readonly Func<CancellationToken, Task<PickLoad>> _load;
    private readonly TimeProvider _time;
    private readonly List<WeakReference<PickField>> _fields = [];

    private readonly bool _rereadWhenEmpty;
    private readonly bool _rereadAlways;

    /// <param name="rereadWhenEmpty">Read again when a form opens while it holds nothing (a read that sends no request).</param>
    /// <param name="rereadAlways">Read again whenever a form opens (a read of what is in memory).</param>
    public PickList(string noun, Func<CancellationToken, Task<PickLoad>> load, TimeProvider time, bool rereadWhenEmpty = false, bool rereadAlways = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(noun);
        Noun = noun;
        _rereadWhenEmpty = rereadWhenEmpty;
        _rereadAlways = rereadAlways;
        _load = load ?? throw new ArgumentNullException(nameof(load));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>What the list holds, in words (<c>pipelines</c>).</summary>
    public string Noun { get; }

    /// <summary>The options, in the order shown.</summary>
    public ObservableCollection<PickOption> Options { get; } = [];

    /// <summary>Whether a read is in progress.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note))]
    public partial bool IsLoading { get; private set; }

    /// <summary>Whether a read finished (with or without a failure): its options can be trusted for warnings only without one.</summary>
    [ObservableProperty]
    public partial bool IsLoaded { get; private set; }

    /// <summary>Why the last read failed, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note))]
    public partial string? Failure { get; private set; }

    /// <summary>When the options were read, or null.</summary>
    public DateTimeOffset? ReadAt { get; private set; }

    /// <summary>How many reads were started (each is at most one request): the tests' count.</summary>
    public int Reads { get; private set; }

    /// <summary>The read in progress or last finished, for tests to await; completed before the first.</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>The quiet line under a field: reading, or why the list could not be read. Null otherwise.</summary>
    public string? Note => IsLoading
        ? $"Reading the {Noun}…"
        : Failure is { } failure ? $"Could not read the {Noun}: {failure} Type the value: it is kept as typed. The list is read again when this form next opens." : null;

    /// <summary>Whether the options are trustworthy for an "unknown value" warning: read, and without a failure.</summary>
    public bool CanWarn => IsLoaded && Failure is null;

    /// <summary>
    /// Starts the first read, unless one was started this session: a field's list opening or typing never reads again
    /// (a failed list waits for <see cref="LoadForForm"/>).
    /// </summary>
    public void EnsureLoaded()
    {
        if (IsLoading || IsLoaded)
        {
            return;
        }

        Loaded = LoadAsync();
    }

    /// <summary>
    /// A form that needs the list opened: the first read, or another after a failure (or, for a list read without a
    /// request, while it is empty). Nothing while a read is in progress or after one that worked.
    /// </summary>
    public void LoadForForm()
    {
        if (IsLoading || (IsLoaded && !_rereadAlways && Failure is null && !(_rereadWhenEmpty && Options.Count == 0)))
        {
            return;
        }

        Loaded = LoadAsync();
    }

    internal void Attach(PickField field)
    {
        _fields.RemoveAll(w => !w.TryGetTarget(out _));
        _fields.Add(new WeakReference<PickField>(field));
    }

    private async Task LoadAsync()
    {
        IsLoading = true;
        Reads++;
        Notify();
        PickLoad result;
        try
        {
            result = await _load(CancellationToken.None);
        }
        catch (AdoApiException ex)
        {
            result = new PickLoad([], ex.Message);
        }

        Options.Clear();
        foreach (var option in result.Options)
        {
            Options.Add(option);
        }

        Failure = result.Failure;
        ReadAt = _time.GetUtcNow();
        IsLoaded = true;
        IsLoading = false;
        Notify();
    }

    private void Notify()
    {
        foreach (var reference in _fields.ToList())
        {
            if (reference.TryGetTarget(out var field))
            {
                field.ListChanged();
            }
        }
    }
}

/// <summary>
/// The pick lists of one connection, kept by Settings › Team profile for the session (Settings is not tied to the connection,
/// so they survive Apply); see <see cref="For"/> for when a connection gets new ones.
/// </summary>
public sealed class ProfileLookups
{
    private string _key = string.Empty;
    private SessionMemory? _memory;

    public ProfileLookups(IProfileLookupSource source, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(time);
        Pipelines = new PickList("pipelines", source.PipelinesAsync, time);
        Repositories = new PickList("repositories", source.RepositoriesAsync, time);
        WorkItemFields = new PickList("work item fields", source.WorkItemFieldsAsync, time);
        Stages = new PickList("stages seen in runs", source.StagesAsync, time, rereadWhenEmpty: true);
        Posted = source.Posted;
        StatusContexts = new PickList("checks on pull requests", _ => Task.FromResult(new PickLoad(Contexts(Posted))), time, rereadAlways: true);
    }

    /// <summary>
    /// The lists of <paramref name="connection"/>: <paramref name="kept"/> while the organisation, the project and what the
    /// connection remembers stay (Apply puts it in place again), new ones for another, for another person, and after a
    /// Disconnect: what one person read is not shown to the next.
    /// </summary>
    internal static ProfileLookups For(ActiveConnection connection, SyncEngine sync, TimeProvider time, ProfileLookups? kept)
    {
        var key = $"{connection.CacheKey}|{connection.ProjectId:N}";
        return kept?._key == key && ReferenceEquals(kept._memory, connection.Memory) ? kept
            : new ProfileLookups(new AdoProfileLookupSource(connection, sync), time) { _key = key, _memory = connection.Memory };
    }

    public PickList Pipelines { get; }

    public PickList Repositories { get; }

    public PickList WorkItemFields { get; }

    public PickList Stages { get; }

    /// <summary>The checks posted on the pull requests read so far, by context (<c>genre/name</c>): from memory, no request.</summary>
    public PickList StatusContexts { get; }

    /// <summary>The statuses on the pull requests read so far, or null.</summary>
    public PostedStatuses? Posted { get; }

    /// <summary>Completes once every list being read is in.</summary>
    internal Task WhenLoadedAsync() => Task.WhenAll(Pipelines.Loaded, Repositories.Loaded, WorkItemFields.Loaded, Stages.Loaded);

    // The check on the most pull requests first.
    private static List<PickOption> Contexts(PostedStatuses? posted) =>
    [
        .. (posted?.All ?? [])
            .SelectMany(p => p.Latest)
            .GroupBy(s => PullRequestRules.ContextKey(s.Context!.Genre, s.Context.Name), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PickOption(g.Key, g.Key, $"on {WordText.Count(g.Count(), "pull request", "pull requests")}")),
    ];
}
