namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// What a token needs to write, as Azure DevOps' own page names it. All are optional, and the app cannot see whether a token
/// has them: it says so, and never that one is there or missing before a write was refused. More of Code than Read is named only
/// while Change pull requests or Start deployments is on, and more of Build only while Start deployments is.
/// </summary>
public static class WriteScopes
{
    /// <summary>It has reading in it.</summary>
    public const string WorkItems = "Work Items: Read & write";

    public const string Threads = "Pull Request Threads: Read & write";

    /// <summary>
    /// For the answer to an approval, and nothing else: Azure DevOps' own page names it, and does not say whether it is enough
    /// (docs/agents/quirks.md).
    /// </summary>
    public const string Approvals = "Pipeline Resources: Use";

    /// <summary>For a vote, auto-complete, publishing a draft, and the description and the pictures of a pull request, and for a new version tag, and nothing else. It lets whoever has the token push code too, which the app never does: only for who turned <see cref="ChangePullRequests"/> or <see cref="StartDeployments"/> on.</summary>
    public const string Code = "Code: Read & write";

    /// <summary>The switch in Settings.</summary>
    public const string ChangePullRequests = "Change pull requests";

    /// <summary>What it turns on.</summary>
    public const string ChangePullRequestsUnder = "Votes, auto-complete, publishing drafts, descriptions, and pictures in descriptions and comments. The first three can merge one";

    /// <summary>What a token with <see cref="Code"/> can do.</summary>
    public const string CodeWarning = "Whoever has that token can push code as you. The app itself never does. Give the token a short life, such as 90 days.";

    /// <summary>For starting a deployment or a roll back, and nothing else: only for who turned <see cref="StartDeployments"/> on. No other write of the app asks for more of Build than Read.</summary>
    public const string Build = "Build: Read & execute";

    /// <summary>The switch in Settings.</summary>
    public const string StartDeployments = "Start deployments";

    /// <summary>What it turns on.</summary>
    public const string StartDeploymentsUnder = "Deploy, redeploy and roll back from the Deployments tab, and tag the next version from Releases. It asks for your fingerprint or screen lock, now and before each";

    /// <summary>What a token with <see cref="Build"/> can do.</summary>
    public const string BuildWarning = "Azure DevOps cannot limit that to some pipelines: whoever has that token can start every pipeline you can. Give the token a short life, such as 90 days.";

    /// <summary>For a deployment, or its check, that was refused.</summary>
    public const string RunRefused = $"Nothing was started. The token may lack {Build}, or you may not start this pipeline.";

    /// <summary>For a new version tag that was refused.</summary>
    public const string TagRefused = $"Nothing was created. The token may lack {Code}, or you may not create tags in this repository.";

    /// <summary>Under <see cref="StartDeployments"/>: what of it needs <see cref="Code"/>.</summary>
    public const string TagsNeed = $"To tag a version it also needs {Code}, which would also let whoever has the token push code. Without it everything else here works.";

    public const string NotSeen = "The app cannot see whether a token may write.";

    public const string RefusedTitle = "Azure DevOps refused it";

    public const string Refused = "Nothing was changed. Most likely the token may only read, or you may not do this here.";

    /// <summary>For the answer to an approval, which has a sheet of its own and says the same on its page.</summary>
    public const string ApprovalRefused = $"Nothing was answered. The token may lack {Approvals}, or you may not answer this one.";

    /// <summary>What a refused write of <see cref="ChangePullRequests"/> needs, as in <see cref="Needed"/>.</summary>
    public static (string Before, string Scope) ForPullRequests { get; } = ("For votes, auto-complete, drafts, descriptions and pictures of pull requests, tick", Code);

    /// <summary>What each is for, in the words before and after its name.</summary>
    public static IReadOnlyList<(string Before, string Scope)> Needed { get; } =
    [
        ("To change a status or a text, or comment on a work item, tick", WorkItems),
        ("For comments on pull requests, tick", Threads),
        ("To approve or reject deployments, tick", Approvals),
    ];
}
