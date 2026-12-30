using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shell.Fixtures;

/// <summary>
/// <c>manifest.json</c> in a fixture folder: the connection the app starts with, and which file answers each
/// Azure DevOps request (method plus path relative to the organisation, query ignored).
/// </summary>
/// <param name="Connection">The saved connection to start with.</param>
/// <param name="Responses">The answers.</param>
/// <param name="Now">
/// The moment fixture mode starts at: the app's clock (<see cref="FixtureClock"/>) begins there and runs on, so ages,
/// sprint phases and "days left" look the same whatever day the fixtures are used. Left out: the real time.
/// </param>
/// <param name="BasedOn">
/// Another fixture folder, relative to this one, whose files, connection, clock and answers this set takes over: a set that
/// only refuses something has nothing else of its own. A connection and answers of its own come before that folder's. That
/// folder may not be based on a third.
/// </param>
/// <param name="Refused">Parts of an address (<c>/_apis/git/</c>): a request with one is answered 403, as to a person without access.</param>
/// <param name="LeftOut">The areas (<see cref="Shared.Access.AccessArea.Key"/>) the settings know as refused from an earlier start.</param>
/// <param name="WikiChanges">Saves of others in the wiki, each arriving right before one's own (<see cref="FixtureWikiChange"/>).</param>
/// <param name="MoreProjects">The organisation's other projects the app works with, each another fixture folder's.</param>
/// <param name="AzureCli">Whether the connection signs in with the Azure CLI (<see cref="FixtureAzureCli"/>) in place of a token.</param>
public sealed record FixtureManifest(
    FixtureConnection? Connection,
    IReadOnlyList<FixtureResponse>? Responses,
    DateTimeOffset? Now = null,
    string? BasedOn = null,
    IReadOnlyList<string>? Refused = null,
    IReadOnlyList<string>? LeftOut = null,
    IReadOnlyList<FixtureProject>? MoreProjects = null,
    IReadOnlyList<FixtureWikiChange>? WikiChanges = null,
    bool AzureCli = false)
{
    /// <summary>The manifest's file name in a fixtures folder.</summary>
    public const string FileName = "manifest.json";
}

/// <summary>Another project of the same organisation: the connection and the answers of another fixture folder, of which only the project's own are taken, before the set's.</summary>
/// <param name="From">That folder, relative to this one; it may not be based on another.</param>
/// <param name="WorkItems">
/// How the numbers of its work items start (<c>["60"]</c>): a batch read of work items is sent to the organisation, so only the
/// numbers asked for say whose it is.
/// </param>
public sealed record FixtureProject(string From, IReadOnlyList<string>? WorkItems = null);

/// <summary>The connection fixture mode starts with; the token is a dummy kept in memory.</summary>
/// <param name="MergeQueue">The merge queue section, as an imported profile would give it.</param>
/// <param name="PullRequests">The pull request section, as an imported profile would give it.</param>
/// <param name="Release">The release section, as an imported profile would give it.</param>
/// <param name="Environments">The environments, as an imported profile would give them.</param>
/// <param name="Deployments">The deployments section, as an imported profile would give it.</param>
/// <param name="Versioning">The versioning section, as an imported profile would give it.</param>
/// <param name="ProfileFile">
/// The profile file (relative to the fixture folder) whose text the connection keeps as if it had been imported: what
/// Settings › Team profile shows and Export writes. Its sections must be the ones above (a test checks it); left out, the
/// editor writes the document from the sections.
/// </param>
public sealed record FixtureConnection(
    string OrganizationUrl,
    string Project,
    Guid ProjectId,
    string Team,
    Guid TeamId,
    string? SignedInAs,
    Shared.Profiles.MergeQueueSettings? MergeQueue = null,
    Shared.Profiles.PullRequestSettings? PullRequests = null,
    Shared.Profiles.ReleaseRhythm? Release = null,
    IReadOnlyList<Shared.Profiles.EnvironmentSettings>? Environments = null,
    Shared.Profiles.DeploymentSettings? Deployments = null,
    Shared.Profiles.VersioningSettings? Versioning = null,
    string? ProfileFile = null)
{
    /// <summary>The profile sections as one record, as an imported profile gives them.</summary>
    [JsonIgnore]
    public Shared.Profiles.ConnectionProfile Profile => new(MergeQueue, PullRequests, Release, Environments, Deployments, Versioning);
}

/// <summary>One answer: <paramref name="File"/> (relative to the folder) for <paramref name="Method"/> <paramref name="Path"/>.</summary>
/// <param name="Method">The HTTP method, <c>GET</c> when left out; <c>PUT</c> and <c>PATCH</c> answer writes, <c>POST</c> queries (WIQL, batch reads; the body is not matched).</param>
/// <param name="Path">The path relative to the organisation, unescaped (<c>Sample Project/_apis/...</c>).</param>
/// <param name="File">The JSON file with the body, or an image (<c>.png</c>, <c>.jpg</c>, <c>.gif</c>) served as its bytes.</param>
/// <param name="Status">The HTTP status, 200 when left out.</param>
/// <param name="Query">
/// Query parameters the request must carry, unescaped, as <c>name=value&amp;name=value</c>; when several entries
/// share a method and path, the one with the most matching parameters answers. Left out: any query matches.
/// </param>
/// <param name="Host">
/// Another host the entry answers on, such as <c>vssps.dev.azure.com</c> (the identity service, profile pictures); then
/// <paramref name="Path"/> is relative to <c>/{organisation name}/</c> on that host. Left out: the organisation's host.
/// </param>
/// <param name="Body">
/// Texts the request's body must each contain (exactly, as sent): a run's dry run (<c>"previewRun":true</c>) and the run
/// itself share a path. Each one counts like a query parameter when the most specific entry is picked. Left out: any body.
/// </param>
/// <param name="Delay">
/// Milliseconds to wait before answering, for a screenshot of a loading state (longer than a screenshot waits, it shows
/// still loading). Left out: at once.
/// </param>
/// <param name="After">
/// How many requests of this method and path are answered by another entry before this one answers, for something somebody
/// else changes meanwhile. Left out: none.
/// </param>
/// <param name="Echo">Whether the request's own body is the answer, as for an item that is replaced whole; <paramref name="File"/> is then not read.</param>
/// <param name="Headers">Headers the answer carries too, such as those of the rate limit. Left out: none.</param>
public sealed record FixtureResponse(
    string? Method,
    string Path,
    string File,
    int? Status,
    string? Query = null,
    string? Host = null,
    IReadOnlyList<string>? Body = null,
    int? Delay = null,
    int? After = null,
    bool Echo = false,
    IReadOnlyDictionary<string, string>? Headers = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(FixtureManifest))]
internal sealed partial class FixtureJsonContext : JsonSerializerContext;
