using System.Collections.ObjectModel;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Brings a list's rows in line with the pull requests read.</summary>
internal static class PullRequestRows
{
    /// <summary>
    /// Shows <paramref name="pr"/>, read at <paramref name="now"/>, as the row of <paramref name="id"/>, newest first; null takes
    /// that row away. The other rows are left as they are.
    /// </summary>
    public static void Put(ObservableCollection<PullRequestRowViewModel> rows, int id, PullRequestSnapshot? pr, DateTimeOffset now, Guid? project)
    {
        var others = rows.Where(r => r.Id != id).Select(r => r.Snapshot!);
        IReadOnlyList<PullRequestSnapshot> shown = pr is null
            ? [.. others]
            : [.. others.Append(pr).OrderByDescending(p => p.CreatedAt ?? DateTimeOffset.MinValue).ThenByDescending(p => p.Id)];
        KeyedListDiffer.ApplyRows(
            rows,
            shown,
            row => row.Id,
            item => item.Id,
            key => new PullRequestRowViewModel(key, project),
            (row, item) =>
            {
                if (row.Id == id)
                {
                    row.Update(item, now);
                    if (pr is not null && row.FullDescription is not null)
                    {
                        row.FullDescription = pr.Description; // read by id, so whole
                    }

                    row.RecordFetch(now);
                }
            });
    }

    /// <summary>
    /// Updates <paramref name="rows"/> in place from <paramref name="items"/>, each stamped with
    /// <paramref name="fetchedAt"/> and brought by the list's read <paramref name="read"/> (<see cref="ReadMarks.Applied"/>); with <paramref name="keepOutdated"/>, not a row whose details are kept from an earlier
    /// read (its checks are as old as that read, which is what a row whose details the list kept is stamped with).
    /// </summary>
    public static void Apply(
        ObservableCollection<PullRequestRowViewModel> rows,
        IReadOnlyList<PullRequestSnapshot> items,
        DateTimeOffset now,
        DateTimeOffset? fetchedAt,
        Guid? project,
        long read,
        bool keepOutdated = false) =>
        KeyedListDiffer.ApplyRows(
            rows,
            items,
            row => row.Id,
            pr => pr.Id,
            id => new PullRequestRowViewModel(id, project),
            (row, pr) =>
            {
                row.Update(pr, now);
                row.ShowListed(pr, read);
                if (pr.DetailsReadAt is { } readAt)
                {
                    row.RecordFetch(readAt);
                }
                else if (!keepOutdated || !row.DetailsOutdated)
                {
                    row.RecordFetch(fetchedAt);
                }
            });
}
