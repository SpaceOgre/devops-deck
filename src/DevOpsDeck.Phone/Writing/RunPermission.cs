namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// That the person has just said who they are, for one run of one pipeline with exactly this body. <see cref="DeploymentStarts"/> makes
/// one when Android's question succeeds and at no other time.
/// </summary>
internal sealed class RunPermission(int pipeline, string body, TimeProvider time) : Permission<(int Pipeline, string Body)>((pipeline, body), time)
{
    internal const string GoneWords = "Nothing was started: the app was left, or it took too long after you said who you are. Check it again.";

    internal bool TryUse(int id, string sent) => TryUse((id, sent));
}

/// <summary>The same for a roll back: for one stage of one run, once more, and no other.</summary>
internal sealed class RollBackPermission(int run, string stage, TimeProvider time) : Permission<(int Run, string Stage)>((run, stage), time)
{
    internal const string GoneWords = "Nothing was started: the app was left, or it took too long after you said who you are. Tap Go on again.";

    internal bool TryUse(int id, string again) => TryUse((id, again));
}

/// <summary>The same for a new tag: of this name, in this repository, on this commit, and no other.</summary>
internal sealed class TagPermission(string repository, string name, string commit, TimeProvider time)
    : Permission<(string Repository, string Name, string Commit)>((repository, name, commit), time)
{
    internal const string GoneWords = "Nothing was created: the app was left, or it took too long after you said who you are. Try again.";

    internal bool TryUse(string repository, string name, string commit) => TryUse((repository, name, commit));
}
