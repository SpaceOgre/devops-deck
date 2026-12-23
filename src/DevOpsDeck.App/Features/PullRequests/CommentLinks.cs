using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The Comments tab's links: its threads, in the order shown. j/k move the selected thread (as Shift+J / Shift+K), Enter
/// shows the selected one in its file's diff (a thread on the pull request itself has nowhere to go).
/// </summary>
internal sealed class CommentLinks(PullRequestDetailViewModel owner) : IPaneLinks
{
    public int Count => owner.Comments.UnresolvedThreads.Count + (owner.Comments.IsResolvedExpanded ? owner.Comments.ResolvedThreads.Count : 0);

    public bool Move(int delta) => owner.Comments.MoveThread(delta) is not null;

    public bool OpenCurrent() => owner.ShowInDiff(owner.Comments.SelectedThread);
}
