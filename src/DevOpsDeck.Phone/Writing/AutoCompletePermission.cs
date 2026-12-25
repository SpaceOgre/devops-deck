namespace DevOpsDeck.Phone.Writing;

/// <summary>The yes to setting or cancelling auto-complete on one pull request, at the commit that was shown and with exactly the options that were.</summary>
/// <param name="pullRequest">Its number.</param>
/// <param name="change">Which of the two.</param>
/// <param name="commit">The commit that was shown; empty for cancelling, which is right at any.</param>
/// <param name="options">The completion options as they are sent; empty for cancelling, which sends none.</param>
/// <param name="time">The clock.</param>
internal sealed class AutoCompletePermission(int pullRequest, AutoCompleteChange change, string commit, string options, TimeProvider time)
    : Permission<(int PullRequest, AutoCompleteChange Change, string Commit, string Options)>((pullRequest, change, commit, options), time)
{
    internal bool TryUse(int id, AutoCompleteChange given, string at, string with) => TryUse((id, given, at, with));
}
