namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// What a person chooses for the whole detail pane, which stays from one pull request to the next. Over all projects each has a
/// pane of its own, so the one shown next takes it over. The tab is not among them: it is each pull request's own.
/// </summary>
internal static class PaneChoices
{
    public static void TakeOver(PullRequestDetailViewModel before, PullRequestDetailViewModel next)
    {
        next.FileTree.HideViewed = before.FileTree.HideViewed;
        TakeOver(before.FileDiff, next.FileDiff);
        TakeOver(before.CommitDiff.FileDiff, next.CommitDiff.FileDiff);

        // Shown or not and how wide is saved, and followed when the pane is shown.
        next.UpdateTreeColumn();
    }

    private static void TakeOver(FileDiffViewModel before, FileDiffViewModel next)
    {
        if (next.ShowResolved != before.ShowResolved)
        {
            next.ToggleResolved();
        }
    }
}
