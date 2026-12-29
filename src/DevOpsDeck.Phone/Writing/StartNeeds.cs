using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Writing;

/// <summary>What a switch turns on, or a scope is for.</summary>
/// <param name="Scope">The scope, as Azure DevOps' own page names it.</param>
/// <param name="For">What it is for, what a token with it can do, or both.</param>
public sealed record ScopeNeed(string Scope, string For);

/// <summary>
/// What Start deployments is for in this project, by its team profile: each of the two has a scope of its own, and only what the profile
/// has is named.
/// </summary>
/// <param name="Deploys">The profile has deploy targets.</param>
/// <param name="Tags">The profile says how versions are tagged.</param>
public sealed record StartNeeds(bool Deploys, bool Tags)
{
    /// <summary>By the profile of this connection; without a connection it is not known, and both are named.</summary>
    public static StartNeeds Of(PhoneSession? session) => session is null ? new(true, true)
        : new(session.Team?.Deployments is not null, session.Team?.Releases is not null);

    /// <summary>Under the switch.</summary>
    public string Under
    {
        get
        {
            const string Asks = "It asks for your fingerprint or screen lock, now and before each";
            return (Deploys, Tags) switch
            {
                (true, true) => $"Deploy, redeploy and roll back from the Deployments tab, and tag the next version from Releases. {Asks}",
                (true, false) => $"Deploy, redeploy and roll back from the Deployments tab. {Asks}",
                (false, true) => $"Tag the next version from Releases. {Asks}",
                (false, false) => "This project's team profile has nothing to deploy and no versions to tag",
            };
        }
    }

    /// <summary>What the token needs for each, in Settings.</summary>
    public IReadOnlyList<ScopeNeed> Boxes =>
    [
        .. Deploys ? [new ScopeNeed(WriteScopes.Build, $"To deploy. {WriteScopes.BuildWarning}")] : Array.Empty<ScopeNeed>(),
        .. Tags ? [new ScopeNeed(WriteScopes.Code, $"To tag a version. {WriteScopes.CodeWarning}{(Deploys ? " Without it you can still deploy." : string.Empty)}")] : Array.Empty<ScopeNeed>(),
    ];

    /// <summary>What a new token is ticked for, by the switches that are on.</summary>
    /// <param name="changesPullRequests">Change pull requests is on.</param>
    /// <param name="starts">Start deployments is on.</param>
    public IReadOnlyList<ScopeNeed> ForToken(bool changesPullRequests, bool starts)
    {
        const string Tagging = $"to tag the next version, as {WriteScopes.StartDeployments} is on";
        var tags = starts && Tags;
        List<ScopeNeed> needs = [];
        if (changesPullRequests)
        {
            needs.Add(new(WriteScopes.Code, $"for votes, auto-complete, drafts, descriptions and pictures of pull requests, as {WriteScopes.ChangePullRequests} is on"
                + $"{(tags ? $", and {Tagging}" : string.Empty)}, instead of Read. {WriteScopes.CodeWarning}"));
        }
        else if (tags)
        {
            needs.Add(new(WriteScopes.Code, $"optional: {Tagging}, instead of Read. {WriteScopes.CodeWarning}"));
        }

        if (starts && Deploys)
        {
            needs.Add(new(WriteScopes.Build, $"for starting deployments, as {WriteScopes.StartDeployments} is on, instead of Read. {WriteScopes.BuildWarning}"));
        }

        return needs;
    }
}
