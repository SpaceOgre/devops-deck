namespace DevOpsDeck.App.Shared.Connection;

/// <summary>A personal access token scope the app uses, and what for.</summary>
/// <param name="Scope">The scope as Azure DevOps names it on the token page.</param>
/// <param name="Access">The access level to tick.</param>
/// <param name="Purpose">What the app uses it for.</param>
/// <param name="Without">What is missing when the token does not have it.</param>
/// <param name="Gives">What of the app works with it, in a few words.</param>
/// <param name="IsOptional">The app connects and works without it, but for what <paramref name="Without"/> names.</param>
public sealed record TokenScope(string Scope, string Access, string Purpose, string Without, string Gives, bool IsOptional = false)
{
    /// <summary>What to tick on the token's page, in words: <c>Code: read and write</c>.</summary>
    public string Tick => $"{OnPage ?? Scope}: {Access.ToLowerInvariant().Replace("&", "and", StringComparison.Ordinal)}";

    /// <summary>How messages name it: <c>Graph (Read)</c>.</summary>
    public string Label => $"{OnPage ?? Scope} ({Access})";

    /// <summary>The scope as the token page names it, where <see cref="Scope"/> is a name of the app's own; else null.</summary>
    public string? OnPage { get; init; }

    /// <summary>The line under the purpose: whether it can be left out, and what is then missing.</summary>
    public string Note => IsOptional ? $"Optional. Without it: {Without}" : $"Needed. Without it: {Without}";
}

/// <summary>
/// The scopes to give the token: the one list the Connect screen shows and messages name scopes from. A new endpoint
/// with a scope that is not here adds it.
/// </summary>
public static class TokenScopes
{
    public static TokenScope Code { get; } = new(
        "Code", "Read & write", "pull requests, diffs, comments, votes, auto-complete, tags, releases, code search",
        "no pull requests, releases or code search.", "Pull requests and code");

    public static TokenScope Build { get; } = new(
        "Build", "Read & execute", "pipeline runs and logs, run, rerun and cancel, deploying, waiting approvals",
        "no pipeline runs, deployments or approvals.", "Pipelines");

    public static TokenScope WorkItems { get; } = new(
        "Work Items", "Read & write", "work items, sprints and the backlog, state changes, work item search",
        "no work items or sprints.", "Work items and sprints");

    public static TokenScope ProjectAndTeam { get; } = new(
        "Project and Team", "Read", "projects, teams and team members",
        "connecting cannot list the projects and teams.", "Projects and teams");

    public static TokenScope PipelineResources { get; } = new(
        "Pipeline Resources", "Use", "approving and rejecting deployments",
        "a deploy approval cannot be answered from the app.", "Deploy approvals", IsOptional: true);

    public static TokenScope Identity { get; } = new(
        "Identity", "Read", "names of people mentioned in a pull request",
        "some mentioned people show as unknown users.", "Names of mentioned people", IsOptional: true);

    public static TokenScope Graph { get; } = new(
        "Graph", "Read", "profile pictures",
        "initials instead of pictures.", "Profile pictures", IsOptional: true);

    public static TokenScope TestManagement { get; } = new(
        "Test Management", "Read", "test results and code coverage of a run",
        "no test results or coverage.", "Test results", IsOptional: true);

    public static TokenScope Wiki { get; } = new(
        "Wiki", "Read", "the wiki's pages and their search",
        "no Wiki page, and the search finds no wiki pages.", "The wiki", IsOptional: true);

    /// <summary>The wider Wiki scope: it holds everything of <see cref="Wiki"/>, and is only for those who edit pages in the app.</summary>
    public static TokenScope WikiEditing { get; } = new(
        "Wiki for editing", "Read & write", "saving and creating wiki pages, with their pictures",
        "the wiki can be read, not edited.", "Editing the wiki", IsOptional: true)
    { OnPage = "Wiki" };

    public static TokenScope VariableGroups { get; } = new(
        "Variable Groups", "Read", "the variable groups of the project's Library",
        "no Library tab on the Pipelines page.", "The Library", IsOptional: true);

    /// <summary>The wider Variable Groups scope, for saving a group alone. It holds everything of <see cref="VariableGroups"/>.</summary>
    public static TokenScope VariableGroupsManage { get; } = new(
        "Variable Groups for editing", "Read, create & manage", "changing a variable group; it lets the token change every group you may change",
        "the Library can be read and not changed.", "Editing the Library", IsOptional: true)
    { OnPage = "Variable Groups" };

    /// <summary>
    /// The wider Code scope, for one thing only: a message on a new tag. It holds everything of <see cref="Code"/>, and more
    /// than the app uses, so it is never asked for.
    /// </summary>
    public static TokenScope TagMessages { get; } = new(
        "Code for tag messages", "Read, write & manage", "a message on a new tag; it also lets the token create and manage repositories",
        "a new tag has no message. The app needs it for nothing else.", "Messages on new tags", IsOptional: true)
    { OnPage = "Code" };

    /// <summary>Every scope, the needed ones first.</summary>
    public static IReadOnlyList<TokenScope> All { get; } =
        [Code, Build, WorkItems, ProjectAndTeam, PipelineResources, Identity, Graph, TestManagement, Wiki, WikiEditing, VariableGroups, VariableGroupsManage, TagMessages];
}
