namespace DevOpsDeck.Phone.Writing;

/// <summary>The yes to publishing one draft, at the commit that was shown.</summary>
/// <param name="pullRequest">Its number.</param>
/// <param name="commit">The commit that was shown.</param>
/// <param name="time">The clock.</param>
internal sealed class PublishPermission(int pullRequest, string commit, TimeProvider time) : Permission<(int PullRequest, string Commit)>((pullRequest, commit), time)
{
    internal bool TryUse(int id, string at) => TryUse((id, at));
}
