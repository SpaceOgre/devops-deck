using DevOpsDeck.App.Features.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// That the person has just said yes to one vote on one pull request at one commit; who they are too, where the vote can merge it.
/// <see cref="PullRequestVotes"/> makes one then and at no other time.
/// </summary>
internal sealed class VotePermission(int pullRequest, PullRequestVote vote, string commit, TimeProvider time) : Permission<(int PullRequest, PullRequestVote Vote, string Commit)>((pullRequest, vote, commit), time)
{
    internal const string GoneWords = "Nothing was sent: the app was left, or it took too long. Try again.";

    internal bool TryUse(int id, PullRequestVote given, string at) => TryUse((id, given, at));
}
