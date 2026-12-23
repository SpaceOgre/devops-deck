using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// The Merge queue page's keys: its rows are pull requests, so the selection's kind is the pull request slice's
/// (<see cref="PullRequestKeyboard.Kind"/>: A approves, C sets auto-complete, 1–4 the pane's tabs, …), the same as on home,
/// the Pull requests page and a pull request beside. Make and Remove priority have no key (see <see cref="MergeQueueActions"/>).
/// </summary>
public static class MergeQueueKeyboard
{
    /// <summary>The page's keys now: the selected pull request and its kind.</summary>
    public static PaneKeyMap MapFor(MergeQueueViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var subject = page.SubjectName;
        return new PaneKeyMap(subject, subject is null ? null : PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]);
    }
}
