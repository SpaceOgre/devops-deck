namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// What a token needs to write, as Azure DevOps' own page names it. Both are optional, and the app cannot see whether a token
/// has them: it says so, and never that one is there or missing before a write was refused. Never more of Code than Read.
/// </summary>
public static class WriteScopes
{
    /// <summary>It has reading in it.</summary>
    public const string WorkItems = "Work Items: Read & write";

    public const string Threads = "Pull Request Threads: Read & write";

    public const string NotSeen = "The app cannot see whether a token may write.";

    public const string RefusedTitle = "Azure DevOps refused it";

    public const string Refused = "Nothing was changed. Most likely the token may only read, or you may not do this here.";

    /// <summary>What each is for, in the words before and after its name.</summary>
    public static IReadOnlyList<(string Before, string Scope)> Needed { get; } =
    [
        ("To change a status or comment on a work item, tick", WorkItems),
        ("For comments on pull requests, tick", Threads),
    ];
}
