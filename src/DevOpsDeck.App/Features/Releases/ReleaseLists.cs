using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The Releases page's data for a connection (part of the slice's public contract): one sync source (visible 60 s,
/// background 5 min, key <c>git/version-tags/{projectId}/{repository}</c>) holding the sprints and the version tags with
/// their dates, shared through a <see cref="ConnectionShared{T}"/> by every page that leases it (the Releases
/// page); plus the per-connection memory for what is read on selection: a version's contents and commit ancestry.
/// <see cref="Acquire"/> refuses a connection without <c>versioning</c>, so nothing is ever read for one.
/// </summary>
public sealed partial class ReleaseLists : ConnectionList<ReleaseData>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<ReleaseLists> _shared = new();

    private readonly TeamReads _team;
    private readonly ProjectRepositories _repositories;

    private ReleaseLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadVersionTags.SourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.Releases }, ReleasesJsonContext.Default.ReleaseData)
    {
        _team = TeamReads.For(connection, sync.Time);
        _repositories = ProjectRepositories.For(connection, sync.Time);
        Contents = new LoadVersionContents(connection, sync.Store, sync.Time);
        Ancestry = new CommitAncestry(connection);
    }

    protected override Task<ReleaseData> LoadAsync(CancellationToken cancellationToken) =>
        LoadVersionTags.RunAsync(Connection, Value, cancellationToken, _team, _repositories);

    protected override void OutdateKept()
    {
        _team.Outdate();

        // Not found (or nothing read yet): it may have been created or renamed since. A known id is kept, so nothing asks again.
        if (Value is not { IsCurrent: true, RepositoryId: not null })
        {
            _repositories.Outdate();
        }
    }

    /// <summary>Raised after <see cref="Value"/> changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The last value read (or cached), or null before the first.</summary>
    public ReleaseData? Value { get; private set; }

    /// <summary>Every dated sprint with its freeze and expected Prod day, in freeze order.</summary>
    public IReadOnlyList<SprintDates> SprintDates { get; private set; } = [];

    /// <summary>Each dated sprint's version line (empty unless <c>versioning.perSprint</c>).</summary>
    public IReadOnlyList<SprintVersion> SprintVersions { get; private set; } = [];

    /// <summary>A version's contents, on demand (kept for the run between tags).</summary>
    public LoadVersionContents Contents { get; }

    /// <summary>"Does A contain B", on demand (kept for the run).</summary>
    public CommitAncestry Ancestry { get; }

    /// <summary>The release data of <paramref name="connection"/> while a page leases it, else null; takes no lease.</summary>
    public static ReleaseLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the release data of <paramref name="connection"/>: the first lease starts the source (call on the UI
    /// thread), the last one disposed stops it. Throws for a connection whose profile has no <c>versioning</c>: the
    /// Releases page does not exist for it (<c>PageDefinition.IsAvailable</c>), so nothing may read for it.
    /// </summary>
    public static ConnectionShared<ReleaseLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        if (!connection.Profile.HasVersioning)
        {
            throw new InvalidOperationException("Release data needs a profile with a versioning section.");
        }

        return _shared.Acquire(connection, () => new ReleaseLists(connection, sync));
    }

    protected override void Apply(ReleaseData value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // A cached value of an older shape is shown without its dates until the refresh reads them again.
        var shown = value.IsCurrent ? value : value with { Tags = [.. value.Tags.Select(t => t with { Date = null })] };
        var release = Connection.Profile.Release;
        SprintDates = ReleaseDates.Of(shown.Sprints, release);
        SprintVersions = Releases.SprintVersions.Assign(SprintDates, shown.Tags, Connection.Profile.Versioning);
        Value = shown;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

// Enums as names, as in every cache context, so a renumbered enum never misreads a cached snapshot.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(ReleaseData))]
internal sealed partial class ReleasesJsonContext : JsonSerializerContext;
