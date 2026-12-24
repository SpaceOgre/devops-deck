using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// The project's wikis: one request when the Wiki page is shown, then every ten minutes while it is. Their pages are read
/// when they are asked for (<see cref="WikiPages"/>), never by this.
/// </summary>
public sealed class WikiLists : ConnectionList<WikiList>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromHours(1);

    private static readonly ConnectionShared<WikiLists> _shared = new();

    private WikiLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadWikis.SourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.Wiki }, WikiJsonContext.Default.WikiList) =>
        _pages = WikiPages.For(connection, sync.Time);

    private readonly WikiPages _pages;

    /// <summary>Raised after <see cref="Value"/> changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The wikis as last read (or cached), or null before the first.</summary>
    public WikiList? Value { get; private set; }

    /// <summary>Whether the last read was refused as a token without the scope is: the page then names the scope.</summary>
    public bool IsRefused { get; private set; }

    /// <summary>A lease on the wikis of <paramref name="connection"/>: the first starts the source, the last one disposed stops it.</summary>
    public static ConnectionShared<WikiLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new WikiLists(connection, sync));
    }

    protected override async Task<WikiList> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var wikis = await LoadWikis.RunAsync(Connection, cancellationToken);
            IsRefused = false;
            return wikis;
        }
        catch (AdoApiException ex)
        {
            IsRefused = ex.Kind is AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden;
            throw;
        }
    }

    protected override void Apply(WikiList value)
    {
        Value = value;
        _pages.Wikis = value;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
