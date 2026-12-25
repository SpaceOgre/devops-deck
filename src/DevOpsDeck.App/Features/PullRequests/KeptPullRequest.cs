using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Reads a panel's kept pull request (<c>RowSelection.Kept</c>) after each refresh, and says why it left its group.</summary>
public sealed class KeptPullRequest(PullRequestPanel panel, ActiveConnection connection)
{
    private bool _byId;

    /// <summary>Whether a read by id, with its checks and threads, started since <paramref name="mark"/>: F5 then reads neither again.</summary>
    public bool ReadByIdSince(long mark) => _byId && panel.Detail.Selection.KeptRead.StartedSince(mark);

    /// <summary>
    /// The pull request from my lists when one still has it (approved, it is in "Other", which home does not show): no
    /// request; else by id (<see cref="LoadPullRequests.ByIdAsync"/>).
    /// </summary>
    public async Task<Func<string?>> ReadAsync(PullRequestRowViewModel row, CancellationToken cancellationToken)
    {
        var lists = panel.Lists;
        _byId = !panel.IsMine || lists.Find(row.Id) is null;
        if (!_byId)
        {
            var listed = lists.Find(row.Id)!;
            return () =>
            {
                row.Update(listed, lists.Now);
                row.ShowListed(listed, lists.ReviewingMarks.Applied);
                row.RecordFetch(lists.ReviewingSource.LastUpdated);
                return Reason(row);
            };
        }

        var show = await ReadByIdAsync(connection, row, panel.Detail, cancellationToken);
        return () =>
        {
            show(lists.Now);
            return Reason(row);
        };
    }

    /// <summary>
    /// Reads the kept pull request by id (four requests, five with a priority label in the profile): what it returns shows it
    /// as of a time, its checks and threads with it, and says whether it is completed or abandoned (null: neither).
    /// </summary>
    public static async Task<Func<DateTimeOffset, string?>> ReadByIdAsync(
        ActiveConnection connection, PullRequestRowViewModel row, PullRequestDetailViewModel detail, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(detail);
        var read = await LoadPullRequests.ByIdAsync(connection, row.Id, cancellationToken);
        return now =>
        {
            LetGoPullRequests.Read(connection, read.Snapshot);
            row.Update(read.Snapshot, now);
            row.ApplyDetails(read.Snapshot, now, read.Read);
            row.RecordFetch(now);
            detail.ReloadOutdated(read.Threads, useListedThreads: false);
            return Closed(row);
        };
    }

    /// <summary>Whether the pull request as read is completed or abandoned; one reactivated here is active at once.</summary>
    public static bool IsFinal(PullRequestRowViewModel row) => Closed(row) is not null;

    private static string? Closed(PullRequestRowViewModel row) => row?.Snapshot?.State switch
    {
        PullRequestState.Completed => "Completed",
        PullRequestState.Abandoned => "Abandoned",
        PullRequestState.Active or null => null,
    };

    // As far as what was read says; null when it does not. A vote is the reason only where it took it out of the group.
    private string? Reason(PullRequestRowViewModel row)
    {
        var asked = panel.NeedsMyReview.Contains(row);
        return Closed(row) ?? row.Snapshot switch
        {
            { MyVote: >= PullRequestRules.ApprovedWithSuggestions } when asked => "Approved by you",
            { MyVote: <= PullRequestRules.Rejected } when asked => "Rejected by you",
            { MyVote: <= PullRequestRules.WaitingForAuthor } when asked => "Waiting for the author",
            { IsDraft: true } when asked => "Now a draft",
            not null when panel.Filter.Narrows && !PullRequestFilterRules.Matches(panel.Filter, row) => "No longer matches the filter",
            _ => null,
        };
    }
}
