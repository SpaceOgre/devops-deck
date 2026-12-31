using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Requests;

/// <summary>Where a request goes: the organisation itself, Microsoft's identity service (pictures and mentioned people), or its search service.</summary>
public enum RequestHost
{
    Organisation,
    IdentityService,
    SearchService,
}

/// <summary>One request the phone app can send.</summary>
/// <param name="Client">The client method that sends it (<c>GitClient.GetPullRequestAsync</c>).</param>
/// <param name="Method">GET, or POST for a read whose question does not fit in an address.</param>
/// <param name="Path">
/// The path under the organisation: <c>{name}</c> is one segment, whatever it holds, <c>{n}</c> a number and <c>{id}</c> a
/// GUID. Nothing else in it is variable.
/// </param>
/// <param name="For">What it is read for.</param>
public sealed record PhoneRequest(string Client, string Method, string Path, string For)
{
    public RequestHost Host { get; init; }

    /// <summary>Whether <paramref name="method"/> and <paramref name="path"/> (escaped, no slash first) are this request.</summary>
    public bool Matches(string method, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!string.Equals(method, Method, StringComparison.Ordinal))
        {
            return false;
        }

        var wanted = Path.Split('/');
        var given = path.Split('/');
        return wanted.Length == given.Length && wanted.Zip(given).All(pair => Fits(pair.First, pair.Second));
    }

    private static bool Fits(string wanted, string given) => wanted switch
    {
        // An escaped slash could make two segments of one on the other side.
        "{name}" => given.Length > 0
            && !given.StartsWith('_')
            && !given.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            && !given.Contains("%5c", StringComparison.OrdinalIgnoreCase),
        "{stage}" => given == App.Features.Pipelines.PipelineRunRules.ImplicitStageName || Fits("{name}", given),
        "{n}" => given.Length > 0 && given.All(char.IsAsciiDigit),
        "{id}" => Guid.TryParseExact(given, "D", out _),
        "{reaction}" => CommentReactions.Kinds.Any(k => string.Equals(CommentReactions.ApiType(k), given, StringComparison.Ordinal)),
        _ => string.Equals(wanted, given, StringComparison.OrdinalIgnoreCase),
    };
}

/// <summary>
/// Every read the phone app can send; its few writes are apart, in <see cref="PhoneWrites"/>. <see cref="RequestGuard"/> refuses
/// anything else before it leaves the phone, and <c>PhoneRequestsTests</c> compares the two lists with the client methods the
/// app's code names, so a new call needs a line and a write cannot get one here.
/// </summary>
public static class PhoneRequests
{
    private const string PullRequest = "{name}/_apis/git/repositories/{id}/pullRequests/{n}";

    private const string Runs = "{name}/_apis/build/builds";

    // The one repository that the team profile names, by its name, or the one that its deploy pipeline builds, by its id.
    private const string Versioned = "{name}/_apis/git/repositories/{name}";

    /// <summary>The reads. A POST here is a question that does not fit in an address (<see cref="PostsThatRead"/>).</summary>
    public static IReadOnlyList<PhoneRequest> All { get; } =
    [
        new("CoreClient.GetConnectionDataAsync", "GET", "_apis/connectionData", "who is signed in"),
        new("CoreClient.ListProjectsAsync", "GET", "_apis/projects", "the projects to choose from, when connecting"),
        new("CoreClient.ListTeamsAsync", "GET", "_apis/projects/{id}/teams", "a project's teams to choose from, when connecting"),
        new("CoreClient.ListTeamMembersAsync", "GET", "_apis/projects/{id}/teams/{id}/members", "the team, the first time @ is typed in a comment"),

        new("GitClient.ListRepositoriesAsync", "GET", "{name}/_apis/git/repositories", "the repositories, and whether a token reads code"),
        new("GitClient.ListActivePullRequestsAsync", "GET", "{name}/_apis/git/pullrequests", "the pull request lists"),
        new("GitClient.GetPullRequestAsync", "GET", "{name}/_apis/git/pullrequests/{n}", "one pull request"),
        new("GitClient.ListThreadsAsync", "GET", PullRequest + "/threads", "comments, and their number in the lists"),
        new("GitClient.GetCommentAsync", "GET", PullRequest + "/threads/{n}/comments/{n}", "one comment, before the person changes theirs and right before that is sent"),
        new("GitClient.ListStatusesAsync", "GET", PullRequest + "/statuses", "checks"),
        new("GitClient.ListPolicyEvaluationsAsync", "GET", "{name}/_apis/policy/evaluations", "required checks and reviewers"),
        new("GitClient.ListWorkItemRefsAsync", "GET", PullRequest + "/workitems", "a pull request's work items"),
        new("GitClient.ListIterationsAsync", "GET", PullRequest + "/iterations", "which version of the files to show"),
        new("GitClient.GetIterationChangesAsync", "GET", PullRequest + "/iterations/{n}/changes", "the changed files"),
        new("GitClient.GetBlobAsync", "GET", "{name}/_apis/git/repositories/{id}/blobs/{name}", "a file before and after, and a folder's README"),
        new("GitClient.GetItemContentAsync", "GET", "{name}/_apis/git/repositories/{id}/items", "a file at a commit, when it has no blob id"),
        new("GitClient.GetBranchItemContentAsync", "GET", "{name}/_apis/git/repositories/{id}/items", "a file on a branch, and a picture of a wiki page"),
        new("GitClient.ListItemsAsync", "GET", "{name}/_apis/git/repositories/{id}/items", "what is directly in a folder on a branch"),
        new("GitClient.ListBranchesAsync", "GET", "{name}/_apis/git/repositories/{id}/refs", "the branches to choose from"),

        // With a team profile that says how versions are tagged.
        new("GitClient.ListTagsAsync", "GET", Versioned + "/refs", "the version tags"),
        new("GitClient.ListBranchesAsync", "GET", Versioned + "/refs", "the branches, for the commit of a new version"),
        new("GitClient.GetBranchAsync", "GET", Versioned + "/refs", "one branch, where there are more than are read at once, and before a branch is deployed"),
        new("GitClient.ListCommitsAsync", "GET", Versioned + "/commits", "the commit of a new version"),
        new("GitClient.FindCommitAsync", "GET", Versioned + "/commits/{name}", "when a tag without a date of its own was made, before a new one"),
        new("GitClient.GetAnnotatedTagAsync", "GET", Versioned + "/annotatedtags/{name}", "when a version was tagged"),
        new("GitClient.GetCommitsAsync", "POST", Versioned + "/commitsbatch", "when a tag without a date of its own was committed, and the latest commits of the branches to deploy"),
        new("GitClient.GetCommitRangeAsync", "POST", Versioned + "/commitsbatch", "the commits of a version"),

        new("WorkClient.ListTeamIterationsAsync", "GET", "{name}/{name}/_apis/work/teamsettings/iterations", "the team's sprints, and whether a token reads work items"),
        new("WorkClient.GetTeamSettingsAsync", "GET", "{name}/{name}/_apis/work/teamsettings", "where the team's backlog is"),
        new("WorkClient.GetBacklogConfigurationAsync", "GET", "{name}/{name}/_apis/work/backlogconfiguration", "which types are stories, and the backlog's order"),
        new("WorkClient.GetTeamFieldValuesAsync", "GET", "{name}/{name}/_apis/work/teamsettings/teamfieldvalues", "the team's areas"),
        new("WorkItemsClient.QueryIdsAsync", "POST", "{name}/_apis/wit/wiql", "which work items are mine, in a sprint or in the backlog"),
        new("WorkItemsClient.GetBatchAsync", "POST", "_apis/wit/workitemsbatch", "work items' titles and states"),
        new("WorkItemsClient.GetDetailsAsync", "POST", "_apis/wit/workitemsbatch", "one work item's texts, tags and links"),
        new("WorkItemsClient.ListCommentsAsync", "GET", "{name}/_apis/wit/workItems/{n}/comments", "a work item's discussion"),
        new("WorkItemsClient.GetCommentAsync", "GET", "{name}/_apis/wit/workItems/{n}/comments/{n}", "one comment, before the person changes theirs and right before that is sent"),
        new("WorkItemsClient.CheckProjectAsync", "POST", "_apis/wit/workitemsbatch", "which project a work item is in, before a comment on it is changed"),
        new("WorkItemsClient.ListStatesAsync", "GET", "{name}/_apis/wit/workitemtypes/{name}/states", "a type's states and colours"),
        new("WorkItemsClient.GetTypeAsync", "GET", "{name}/_apis/wit/workitemtypes/{name}", "a type's colour"),

        new("WorkItemsClient.QueryArtifactUrisAsync", "POST", "{name}/_apis/wit/artifacturiquery", "the work items of a version's commits"),
        new("WorkItemsClient.IsOwnProjectAsync", "GET", "_apis/projects/{id}", "a renamed project's current name"),

        // Build: Read, all of them; the test results need Test Management: Read.
        new("BuildClient.ListProjectRunsAsync", "GET", Runs, "the project's runs of the last week"),
        new("BuildClient.ListRunsAsync", "GET", Runs, "my runs that failed"),
        new("BuildClient.ListRunsByIdAsync", "GET", Runs, "one run, and the runs that wait for an approval"),
        new("BuildClient.ListDefinitionRunsAsync", "GET", Runs, "the last runs of the team profile's pipelines"),
        new("BuildClient.ListRepositoryRunsAsync", "GET", Runs, "the builds of a new version's commit, and what earlier tags started"),
        new("BuildClient.ListPipelineRunsAsync", "GET", Runs, "the later runs of a pipeline whose run waits for an approval"),
        new("BuildClient.ListUnfinishedRunsAsync", "GET", Runs, "the runs that have not finished, for what is on its way"),
        new("BuildClient.ListDefinitionsAsync", "GET", "{name}/_apis/build/definitions", "the project's pipelines, while some are hidden from the list"),
        new("BuildClient.GetDefinitionAsync", "GET", "{name}/_apis/build/definitions/{n}", "which repository the deploy pipeline builds, for the branches to deploy"),
        new("BuildClient.GetRunAsync", "GET", Runs + "/{n}", "a run the app started, until the lists have it"),
        new("BuildClient.GetTimelineAsync", "GET", Runs + "/{n}/timeline", "a run's stages, jobs and steps"),
        new("BuildClient.GetEarlierTimelineAsync", "GET", Runs + "/{n}/timeline/{id}", "how a deploy stage ended before it was run again"),
        new("BuildClient.GetRunYamlAsync", "GET", Runs + "/{n}/logs/{n}", "a run's YAML, for which stage waits for which"),
        new("BuildClient.GetLogTailAsync", "GET", Runs + "/{n}/logs/{n}", "the end of a step's log"),
        new("BuildClient.GetLogTailAsync", "GET", Runs + "/{n}/logs", "how many lines a long log has"),
        new("ApprovalsClient.ListPendingAsync", "GET", "{name}/_apis/pipelines/approvals", "the approvals that wait"),
        new("ApprovalsClient.GetAsync", "GET", "{name}/_apis/pipelines/approvals/{id}", "whether a stage was rejected or timed out"),
        new("ApprovalsClient.GetWithPermissionsAsync", "GET", "{name}/_apis/pipelines/approvals/{id}", "one approval, before it is answered"),
        new("ApprovalsClient.GetCheckConfigurationAsync", "GET", "{name}/_apis/pipelines/checks/configurations/{n}", "how long an approval waits"),
        new("ApprovalsClient.GetCheckSuiteAsync", "GET", "{name}/_apis/pipelines/checks/runs/{id}", "what an approval is for"),
        new("TestClient.ListRunsForBuildAsync", "GET", "{name}/_apis/test/runs", "how many tests failed, passed and were skipped"),
        new("TestClient.ListFailedResultsAsync", "GET", "{name}/_apis/test/runs/{n}/results", "the failed tests"),
        new("TestClient.ListResultsAsync", "GET", "{name}/_apis/test/runs/{n}/results", "which test project a test run is of"),
        new("TestClient.GetCoverageSummaryAsync", "GET", "{name}/_apis/test/codecoverage", "how much of the code the tests cover"),

        new("IdentitiesClient.ReadAsync", "GET", "_apis/identities", "names of mentioned people") { Host = RequestHost.IdentityService },
        new("AvatarClient.GetAvatarAsync", "GET", "_apis/graph/Subjects/{name}/avatars", "a person's picture") { Host = RequestHost.IdentityService },

        new("SearchClient.SearchWorkItemsAsync", "POST", "{name}/_apis/search/workitemsearchresults", "work items, when the person asks for a search")
        {
            Host = RequestHost.SearchService,
        },
        new("SearchClient.SearchCodeAsync", "POST", "{name}/_apis/search/codesearchresults", "code, when the person asks for a search in it")
        {
            Host = RequestHost.SearchService,
        },

        // Wiki: Read, all of them but who changed a page, which needs Code: Read.
        new("WikiClient.ListAsync", "GET", "{name}/_apis/wiki/wikis", "the project's wikis, and whether a token reads them"),
        new("WikiClient.GetPageAsync", "GET", "{name}/_apis/wiki/wikis/{id}/pages", "a wiki page, the pages below one, and all of them for finding one"),
        new("WikiClient.GetPageByIdAsync", "GET", "{name}/_apis/wiki/wikis/{id}/pages/{n}", "which page a link with a number names"),
        new("GitClient.GetLastCommitAsync", "GET", "{name}/_apis/git/repositories/{id}/commits", "who changed a wiki page last"),
        new("SearchClient.SearchWikiAsync", "POST", "{name}/_apis/search/wikisearchresults", "wiki pages, when the person asks for a search in them")
        {
            Host = RequestHost.SearchService,
        },

        // Pictures in a description or a comment, by their own address.
        new("AdoHttp.GetFileAsync", "GET", PullRequest + "/attachments/{name}", "a picture in a pull request"),
        new("AdoHttp.GetFileAsync", "GET", "{name}/_apis/wit/attachments/{id}", "a picture in a work item"),
        new("AdoHttp.GetFileAsync", "GET", "_apis/wit/attachments/{id}", "a picture in a work item"),
    ];

    /// <summary>The POSTs in <see cref="All"/>, named once more so that a new one is a decision: each only reads.</summary>
    public static IReadOnlyList<string> PostsThatRead { get; } =
    [
        "WorkItemsClient.QueryIdsAsync",
        "WorkItemsClient.GetBatchAsync",
        "WorkItemsClient.GetDetailsAsync",
        "WorkItemsClient.CheckProjectAsync",
        "SearchClient.SearchWorkItemsAsync",
        "SearchClient.SearchCodeAsync",
        "SearchClient.SearchWikiAsync",
        "GitClient.GetCommitsAsync",
        "GitClient.GetCommitRangeAsync",
        "WorkItemsClient.QueryArtifactUrisAsync",
    ];

    /// <summary>The request in <see cref="All"/> that <paramref name="uri"/> is for <paramref name="organisation"/>, or null.</summary>
    /// <param name="organisation">The connected organisation.</param>
    /// <param name="project">The connected project, the only one that is searched; null while none is chosen: no search.</param>
    /// <param name="method">The request's method.</param>
    /// <param name="uri">Where it goes.</param>
    public static PhoneRequest? Find(AdoOrganization organisation, string? project, string method, Uri uri)
    {
        ArgumentNullException.ThrowIfNull(organisation);
        ArgumentNullException.ThrowIfNull(uri);
        var (host, path) = organisation.Owns(uri)
            ? (RequestHost.Organisation, uri.AbsolutePath[organisation.BaseUri.AbsolutePath.Length..])
            : organisation.IsGraphAvatar(uri) || organisation.IsIdentitiesRead(uri)
                ? (RequestHost.IdentityService, string.Join('/', uri.AbsolutePath.Split('/').Skip(2)))
                : project is not null && organisation.IsSearch(uri, project)
                    ? (RequestHost.SearchService, string.Join('/', uri.AbsolutePath.Split('/').Skip(2)))
                    : (default, null);
        return path is null ? null : All.FirstOrDefault(r => r.Host == host && r.Matches(method, path));
    }
}
