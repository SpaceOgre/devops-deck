using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>The organisation, project and team the app works with, and the clients to call them.</summary>
public sealed class ActiveConnection
{
    private readonly Lock _gate = new();
    private Guid? _userId;
    private string? _userDescriptor;
    private string? _userName;
    private Task<SignedInUser>? _meLoad;

    public ActiveConnection(
        AdoHttp http,
        string project,
        Guid projectId,
        string team,
        Guid teamId,
        Guid? userId = null,
        ConnectionProfile? profile = null,
        string? userDescriptor = null,
        string? userName = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        Http = http;
        Project = project;
        ProjectId = projectId;
        Team = team;
        TeamId = teamId;
        _userId = userId is { } id && id != Guid.Empty ? id : null;
        _userDescriptor = string.IsNullOrWhiteSpace(userDescriptor) ? null : userDescriptor;
        _userName = string.IsNullOrWhiteSpace(userName) ? null : userName;
        Profile = profile ?? ConnectionProfile.None;
        Core = new CoreClient(http);
        Work = new WorkClient(http);
        Git = new GitClient(http, projectId);
        WorkItems = new WorkItemsClient(http, project, projectId);
        Builds = new BuildClient(http, projectId);
        Tests = new TestClient(http);
        Pipelines = new PipelinesClient(http);
        Approvals = new ApprovalsClient(http);
        Avatars = new AvatarClient(http);
        Identities = new IdentitiesClient(http);
        Search = new SearchClient(http);
        IdentityNames = new IdentityNames(Descriptors);
        TeamMembers = new TeamMembers(
            Core,
            projectId == Guid.Empty ? project : projectId.ToString("D"),
            teamId == Guid.Empty ? team : teamId.ToString("D"));

        // Every answer read through this transport teaches the connection's descriptors (the latest connection on it).
        http.OnIdentity = Descriptors.Learn;
        http.OnSignInName = SignInNames.Learn;
    }

    /// <summary>
    /// What the app remembers of this organisation and project while it runs (what was sent and answered), handed on to the
    /// connection that replaces this one for the same project and person.
    /// </summary>
    public SessionMemory Memory { get; init; } = new();

    /// <summary>The subject descriptors learned from the answers read on this connection (see <see cref="PersonDescriptors"/>).</summary>
    public PersonDescriptors Descriptors { get; } = new();

    /// <summary>The sign-in names learned from the answers read on this connection, for a person's card (see <see cref="PersonSignInNames"/>).</summary>
    public PersonSignInNames SignInNames { get; } = new();

    /// <summary>
    /// The project's own address, ending in a slash (<c>https://dev.azure.com/contoso-test/Sample%20Project/</c>): every web
    /// page of the project the app opens is built from it.
    /// </summary>
    public string ProjectUrl => $"{Organization.BaseUri.AbsoluteUri}{AdoPath.Segment(Project)}/";

    /// <summary>The names of people read by id on this connection, for person mentions (see <see cref="People.IdentityNames"/>).</summary>
    public IdentityNames IdentityNames { get; }

    /// <summary>The team's members, read at most once on this connection (mention suggestions).</summary>
    public TeamMembers TeamMembers { get; }

    public AdoOrganization Organization => Http.Organization;

    public string Project { get; }

    public Guid ProjectId { get; }

    public string Team { get; }

    public Guid TeamId { get; }

    /// <summary>The imported profile's sections: merge queue, pull request defaults, release rhythm.</summary>
    public ConnectionProfile Profile { get; }

    /// <summary>The signed-in user's identity id, once known (saved, or from <see cref="GetSignedInUserAsync"/>).</summary>
    public Guid? UserId
    {
        get
        {
            lock (_gate)
            {
                return _userId;
            }
        }
    }

    /// <summary>
    /// The signed-in user's subject descriptor (<c>connectionData</c>'s <c>authenticatedUser.subjectDescriptor</c>), what
    /// their picture is read by, once known; null when not yet checked or not sent.
    /// </summary>
    public string? UserDescriptor
    {
        get
        {
            lock (_gate)
            {
                return _userDescriptor;
            }
        }
    }

    public AdoHttp Http { get; }

    public CoreClient Core { get; }

    public WorkClient Work { get; }

    public GitClient Git { get; }

    public WorkItemsClient WorkItems { get; }

    public BuildClient Builds { get; }

    /// <summary>A build's test results and code coverage (the Test area, on the organisation's own host).</summary>
    public TestClient Tests { get; }

    /// <summary>Queuing a YAML pipeline's run and its dry run (Deploy and Redeploy).</summary>
    public PipelinesClient Pipelines { get; }

    public ApprovalsClient Approvals { get; }

    /// <summary>Profile pictures; read only through the app's <c>IAvatarSource</c>.</summary>
    public AvatarClient Avatars { get; }

    /// <summary>
    /// Identities - Read Identities on the identity service: the second address off the organisation's host that the
    /// token goes to (see docs/agents/platform.md, "Azure DevOps client"). Only person mentions use it.
    /// </summary>
    public IdentitiesClient Identities { get; }

    /// <summary>The search of work items, code and wiki pages (the search service).</summary>
    public SearchClient Search { get; }

    /// <summary>The connection key in the snapshot store: the organisation's base URL.</summary>
    public string CacheKey => Organization.BaseUri.AbsoluteUri;

    /// <summary>
    /// The signed-in user's identity id (votes, "created by me", "needs my review"): the saved one, else
    /// <see cref="GetSignedInUserAsync"/>'s.
    /// </summary>
    public async Task<Guid> GetUserIdAsync(CancellationToken cancellationToken = default) =>
        UserId is { } known ? known : (await GetSignedInUserAsync(cancellationToken)).Id;

    /// <summary>
    /// Who is signed in, from <c>connectionData</c>: asked once and kept for the connection (one request shared by
    /// every caller; each caller's token only stops its own wait). A failed ask is not kept, so the next call tries again.
    /// </summary>
    public Task<SignedInUser> GetSignedInUserAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_meLoad is null || _meLoad.IsFaulted || _meLoad.IsCanceled)
            {
                _meLoad = LoadSignedInUserAsync();
            }

            return _meLoad.WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// The signed-in user's display name (saved, or from the connection check), once known: a mention of them shows it
    /// when the pull request carries them nowhere else.
    /// </summary>
    public string? UserName
    {
        get
        {
            lock (_gate)
            {
                return _userName;
            }
        }
    }

    /// <summary>Records the user id (and subject descriptor and name, when sent) a connection check returned.</summary>
    internal void SetUserId(Guid id, string? descriptor = null, string? name = null)
    {
        if (id == Guid.Empty)
        {
            return;
        }

        lock (_gate)
        {
            _userId = id;
            if (!string.IsNullOrWhiteSpace(descriptor))
            {
                _userDescriptor = descriptor;
            }

            if (!string.IsNullOrWhiteSpace(name))
            {
                _userName = name;
            }
        }
    }

    // Shared by every caller, so it runs to the end whoever stops waiting; it is one small request.
    private async Task<SignedInUser> LoadSignedInUserAsync()
    {
        var data = await Core.GetConnectionDataAsync(CancellationToken.None);
        SetUserId(data.AuthenticatedUser.Id, data.AuthenticatedUser.SubjectDescriptor, data.AuthenticatedUser.DisplayName);
        return new SignedInUser(data.AuthenticatedUser.Id, data.AuthenticatedUser.UniqueName);
    }
}

/// <summary>Who is signed in.</summary>
/// <param name="Id">The identity id (<c>authenticatedUser.id</c>): reviewer ids, <c>System.AssignedTo.id</c>.</param>
/// <param name="UniqueName">The sign-in name identity fields such as <c>System.AssignedTo</c> take; null when Azure DevOps sends none.</param>
public sealed record SignedInUser(Guid Id, string? UniqueName);
