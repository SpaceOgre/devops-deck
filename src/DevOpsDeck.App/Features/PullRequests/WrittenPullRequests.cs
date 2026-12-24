using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// After a write from a pull request opened beside: reads that pull request by id once, and shows it in its row (and the
/// group it now belongs in) in every running list. The lists' other rows wait for their next refresh, unless the read
/// failed: then my lists and All active are read, as after a write from the page. The merge queue decides for itself
/// (<see cref="Read"/>), as a write to one pull request can change the others' places. One instance per connection.
/// </summary>
public sealed class WrittenPullRequests
{
    private static readonly ConditionalWeakTable<ActiveConnection, WrittenPullRequests> _shared = [];

    private readonly ActiveConnection _connection;
    private readonly Dictionary<int, Task> _latest = [];

    private WrittenPullRequests(ActiveConnection connection) => _connection = connection;

    /// <summary>The instance of <paramref name="connection"/>, created on first use.</summary>
    public static WrittenPullRequests For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _shared.GetValue(connection, c => new WrittenPullRequests(c));
    }

    /// <summary>
    /// A pull request written to was read again: its id, and how it is now (null when that read failed). Raised on the UI
    /// thread; a list whose other rows such a write can change reads itself again.
    /// </summary>
    public event Action<int, PullRequestSnapshot?>? Read;

    /// <summary>
    /// Reads the pull request of <paramref name="row"/>, which was just written to, and shows it in the lists. The read goes on
    /// when the caller stops waiting for it: the tab may close.
    /// </summary>
    internal Task<PullRequestById> ReadAsync(PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);

        // The tags as the row shows them: a pull request read by id may carry none.
        var tags = row.Snapshot?.Tags ?? row.LoadedTags;
        var read = LoadPullRequests.ReadByIdAsync(_connection, row.Id, CancellationToken.None);
        _latest[row.Id] = read;
        _ = ShowAsync(read, row, tags);
        return read;
    }

    private async Task ShowAsync(Task<PullRequestById> reading, PullRequestRowViewModel row, IReadOnlyList<string>? tags)
    {
        PullRequestById? read = null;
        try
        {
            read = await reading;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The tab says why; the lists are read instead.
        }

        // A later write's read has the last word.
        if (_latest.GetValueOrDefault(row.Id) != reading)
        {
            return;
        }

        _latest.Remove(row.Id);
        var mine = PullRequestLists.Peek(_connection);
        if (read is null)
        {
            mine?.RefreshFor(row);
            Read?.Invoke(row.Id, null);
            return;
        }

        mine?.Show(read, tags);
        var all = AllPullRequestLists.Peek(_connection);
        all?.Show(read, tags);

        // A refresh on its way may have read it before the write, and would bring that back.
        if (mine is { CreatedSource.IsRefreshing: true })
        {
            mine.CreatedSource.RefreshNow();
        }

        if (mine is { ReviewingSource.IsRefreshing: true })
        {
            mine.ReviewingSource.RefreshNow();
        }

        if (all is { IsRefreshing: true })
        {
            all.RefreshNow();
        }

        Read?.Invoke(row.Id, read.Details.Snapshot);
    }
}
