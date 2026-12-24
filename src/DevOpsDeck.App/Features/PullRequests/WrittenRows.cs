namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The rows of one list shown after a write while a refresh of that list was on its way: that refresh may have read them
/// from before the write, so its answer does not replace them. The refresh after it does (<see cref="Clear"/>).
/// </summary>
internal sealed class WrittenRows
{
    private readonly Dictionary<int, PullRequestSnapshot?> _rows = [];

    /// <summary><paramref name="row"/> is the pull request in this list now; null when it is not in it.</summary>
    public void Add(int id, PullRequestSnapshot? row) => _rows[id] = row;

    /// <summary>The refresh on its way has ended.</summary>
    public void Clear() => _rows.Clear();

    /// <summary><paramref name="items"/> with these rows in place of their own, newest first.</summary>
    public IReadOnlyList<PullRequestSnapshot> Over(IReadOnlyList<PullRequestSnapshot> items) => _rows.Count == 0
        ? items
        : [.. items.Where(p => !_rows.ContainsKey(p.Id)).Concat(_rows.Values.OfType<PullRequestSnapshot>())
            .OrderByDescending(p => p.CreatedAt ?? DateTimeOffset.MinValue).ThenByDescending(p => p.Id)];
}
