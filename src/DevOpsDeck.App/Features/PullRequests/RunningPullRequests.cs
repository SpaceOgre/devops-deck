using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// One pull request list that some page of a connection holds now, for "which list holds this pull request": no lease, no
/// request. A new list is added to <see cref="Of"/> and nowhere else.
/// </summary>
/// <param name="Source">Where its rows come from.</param>
/// <param name="Marks">Which read they show.</param>
/// <param name="Rows">Its rows.</param>
/// <param name="IsAbandoned">Whether it lists abandoned pull requests, which only a question about closed ones looks at.</param>
internal sealed record RunningPullRequests(SyncSource<PullRequestList> Source, ReadMarks Marks, IEnumerable<PullRequestRowViewModel> Rows, bool IsAbandoned)
{
    /// <summary>The pull request <paramref name="id"/> as this list has it, or null.</summary>
    public PullRequestSnapshot? Find(int id) => Rows.FirstOrDefault(r => r.Id == id)?.Snapshot;

    /// <summary>The running lists of <paramref name="connection"/>: both abandoned ones, the ones I opened, the ones I review, All active.</summary>
    public static IEnumerable<RunningPullRequests> Of(ActiveConnection connection)
    {
        foreach (var wholeProject in new[] { false, true })
        {
            if (AbandonedPullRequestLists.Peek(connection, wholeProject) is { } abandoned)
            {
                yield return new(abandoned.Source, abandoned.Marks, abandoned.Rows, IsAbandoned: true);
            }
        }

        if (PullRequestLists.Peek(connection) is { } mine)
        {
            yield return new(mine.CreatedSource, mine.CreatedMarks, mine.CreatedByMe, IsAbandoned: false);
            yield return new(mine.ReviewingSource, mine.ReviewingMarks, mine.NeedsMyReview.Concat(mine.Other), IsAbandoned: false);
        }

        if (AllPullRequestLists.Peek(connection) is { } all)
        {
            yield return new(all.Source, all.Marks, all.Rows, IsAbandoned: false);
        }
    }
}
