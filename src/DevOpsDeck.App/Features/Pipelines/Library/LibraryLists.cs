using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>
/// The project's variable groups: read when the Library is shown, then every five minutes while it is, and never otherwise.
/// They are kept in memory only, so there is no cached list to start from.
/// </summary>
public sealed class LibraryLists : ConnectionList<LibraryGroupList>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromMinutes(5);

    // Not used while the view gives its lease back when it is hidden; the source needs one.
    private static readonly TimeSpan _backgroundInterval = TimeSpan.FromHours(1);

    private static readonly ConnectionShared<LibraryLists> _shared = new();

    private LibraryLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadLibrary.SourceKey(connection), VisibleInterval, _backgroundInterval) { Area = AccessArea.Library }, type: null)
    {
    }

    /// <summary>Raised with each list read.</summary>
    public event EventHandler<LibraryGroupList>? ValueChanged;

    /// <summary>The last list read, or null before the first.</summary>
    public LibraryGroupList? Value { get; private set; }

    /// <summary>A lease on the variable groups of <paramref name="connection"/>: the first starts the source, the last one stops it.</summary>
    public static ConnectionShared<LibraryLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new LibraryLists(connection, sync));
    }

    protected override Task<LibraryGroupList> LoadAsync(CancellationToken cancellationToken) => LoadLibrary.RunAsync(Connection, cancellationToken);

    protected override void Apply(LibraryGroupList value)
    {
        Value = value;
        ValueChanged?.Invoke(this, value);
    }
}
