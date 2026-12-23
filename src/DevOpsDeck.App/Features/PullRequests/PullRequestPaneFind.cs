using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Ctrl+F on a page that has a list filter and the pull request pane (Pull requests, Merge queue): the pane keeps it
/// inside a control with its own find (the file tree, a diff that is shown, the find row: <see cref="FindKeys"/>), and
/// with the detail pane focused on a diff that is shown it opens the diff's find; otherwise (and while a diff loads,
/// failed or shows none) the page's filter box has it.
/// </summary>
public static class PullRequestPaneFind
{
    /// <summary>
    /// Whether the pane takes Ctrl+F from <paramref name="source"/>; <paramref name="started"/> when it opened the diff's
    /// find itself (the key is handled), false when a control inside handles it.
    /// </summary>
    public static bool Takes(object? source, bool detailFocused, PullRequestDetailViewModel? detail, out bool started)
    {
        started = false;
        if (FindKeys.IsWithin(source))
        {
            return true;
        }

        started = detailFocused && detail is { IsAnyDiffShown: true } && detail.StartAction(PullRequestActions.FindInFile.Name);
        return started;
    }
}
