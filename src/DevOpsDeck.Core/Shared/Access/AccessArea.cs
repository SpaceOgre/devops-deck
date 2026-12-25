using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Access;

/// <summary>
/// A part of Azure DevOps a person may or may not see (the code, the runs), known by its main read: what is left out of
/// the app together when Azure DevOps refuses it (<see cref="All"/> lists them, in the order they are named).
/// </summary>
public sealed class AccessArea
{
    private readonly string _mainRead;

    private AccessArea(string key, string name, string refused, string mainRead, bool hasOwnScope = false)
    {
        HasOwnScope = hasOwnScope;
        Key = key;
        Name = name;
        Refused = refused;
        _mainRead = mainRead;
    }

    /// <summary>The code: every list of pull requests.</summary>
    public static AccessArea PullRequests { get; } = new("pullrequests", "pull requests", "the code", "/_apis/git/pullrequests");

    /// <summary>
    /// The runs, which the deployments are read from too. The list of pipelines is not a main read: Azure DevOps has a
    /// permission of its own for it.
    /// </summary>
    public static AccessArea Runs { get; } = new("runs", "pipeline runs", "the runs", "/_apis/build/builds");

    public static AccessArea Approvals { get; } = new("approvals", "approvals", "the approvals", "/_apis/pipelines/approvals");

    public static AccessArea WorkItems { get; } = new("workitems", "work items", "the work items", "/_apis/wit/wiql");

    /// <summary>
    /// The repositories, among which the profile's versioned one is found. That one being closed is an error on the page,
    /// not a refusal of the area.
    /// </summary>
    public static AccessArea Releases { get; } = new("releases", "releases", "the repositories", "/_apis/git/repositories");

    /// <summary>The project's wikis. One page or picture being closed is not a refusal of the area.</summary>
    public static AccessArea Wiki { get; } = new("wiki", "the wiki", "the wikis", "/_apis/wiki/wikis");

    /// <summary>The variable groups of the project's Library: a view of the Pipelines page, not a page.</summary>
    public static AccessArea Library { get; } = new("library", "the library", "the variable groups", "/_apis/distributedtask/variablegroups", hasOwnScope: true);

    public static IReadOnlyList<AccessArea> All { get; } = [PullRequests, Runs, Approvals, WorkItems, Releases, Wiki, Library];

    /// <summary>
    /// Whether a token without its optional scope leaves the area out as a person without access does. Such a token is
    /// answered with 401, as a rejected one is, so the two are told apart first (<see cref="IsScopeMissing"/>).
    /// </summary>
    public bool HasOwnScope { get; }

    /// <summary>How the settings file and the log name it.</summary>
    public string Key { get; }

    /// <summary>What is left out with it, in a sentence: <c>pull requests</c>.</summary>
    public string Name { get; }

    /// <summary>What Azure DevOps refused to show: <c>the code</c>.</summary>
    public string Refused { get; }

    public static AccessArea? Find(string? key) => All.FirstOrDefault(a => a.Key == key);

    /// <summary>
    /// Whether <paramref name="failure"/> is Azure DevOps clearly refusing this area: a 403 to its main read. A
    /// rejected token (401), a sign-in page, a 404, throttling, a server's problem and no answer are not, and neither is a
    /// refusal of one item, pipeline or repository, whose address is another.
    /// </summary>
    public bool IsRefusedBy(AdoApiException? failure) =>
        failure is { Kind: AdoErrorKind.Forbidden, RequestPath: { } path }
        && path.EndsWith(_mainRead, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="failure"/> may be a token without this area's own scope: a 401 to its main read. It is
    /// one only when Azure DevOps accepts the token for something else, which the caller asks.
    /// </summary>
    public bool IsScopeMissing(AdoApiException? failure) =>
        HasOwnScope && failure is { Kind: AdoErrorKind.Unauthorized, RequestPath: { } path }
        && path.EndsWith(_mainRead, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Key;
}
