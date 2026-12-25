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

    // Which groups the person may change, asked beside the first list and on F5, and the groups that answer was about.
    private (IReadOnlySet<int> Known, IReadOnlySet<int> Manageable)? _rights;

    protected override async Task<LibraryGroupList> LoadAsync(CancellationToken cancellationToken)
    {
        var asking = _rights is null ? LoadLibrary.ManageableAsync(Connection, cancellationToken) : null;
        LibraryGroupList list;
        try
        {
            list = await LoadLibrary.RunAsync(Connection, cancellationToken);
        }
        finally
        {
            if (asking is not null)
            {
                await ((Task)asking).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            }
        }

        // Nothing at all may be the token's answer as well as the person's: then it is not known.
        // A project with more groups than are read has an answer that is cut too: what is not in it is then not known.
        if (asking is { IsCompletedSuccessfully: true, Result: { } ids } && ids.Count <= LoadLibrary.MaxGroups)
        {
            _rights = (ids.Count == 0 ? new HashSet<int>() : list.Groups.Select(g => g.Id).ToHashSet(), ids.ToHashSet());
        }

        // A group that came later is not in that answer: not known, so Edit is there and a refusal says why.
        return _rights is not { } rights ? list : list with
        {
            Groups = [.. list.Groups.Select(g => rights.Known.Contains(g.Id) ? g with { MayManage = rights.Manageable.Contains(g.Id) } : g)],
        };
    }

    /// <inheritdoc />
    protected override void OutdateKept() => _rights = null;

    protected override void Apply(LibraryGroupList value)
    {
        Value = value;
        ValueChanged?.Invoke(this, value);
    }
}
