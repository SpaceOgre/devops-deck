using System.Collections.ObjectModel;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Brings a list's rows in line with the pull requests read.</summary>
internal static class PullRequestRows
{
    /// <summary>
    /// Updates <paramref name="rows"/> in place from <paramref name="items"/>, each stamped with
    /// <paramref name="fetchedAt"/>; with <paramref name="keepOutdated"/>, not a row whose details are kept from an earlier
    /// read (its checks are as old as that read).
    /// </summary>
    public static void Apply(
        ObservableCollection<PullRequestRowViewModel> rows,
        IReadOnlyList<PullRequestSnapshot> items,
        DateTimeOffset now,
        DateTimeOffset? fetchedAt,
        bool keepOutdated = false) =>
        KeyedListDiffer.ApplyRows(
            rows,
            items,
            row => row.Id,
            pr => pr.Id,
            id => new PullRequestRowViewModel(id),
            (row, pr) =>
            {
                row.Update(pr, now);
                if (!keepOutdated || !row.DetailsOutdated)
                {
                    row.RecordFetch(fetchedAt);
                }
            });
}
