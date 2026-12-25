using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// What every project of one organisation shares while the app is connected to it: the transport (so one token and one rate
/// limit), the clients that know no project, who is signed in and the people learned from any answer. Each project the app
/// works with is an <see cref="ActiveConnection"/> on it.
/// </summary>
public sealed class OrganisationSession
{
    private readonly Lock _gate = new();
    private Guid? _userId;
    private string? _userDescriptor;
    private string? _userName;
    private Task<SignedInUser>? _meLoad;

    public OrganisationSession(AdoHttp http, Guid? userId = null, string? userDescriptor = null, string? userName = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        Http = http;
        _userId = userId is { } id && id != Guid.Empty ? id : null;
        _userDescriptor = string.IsNullOrWhiteSpace(userDescriptor) ? null : userDescriptor;
        _userName = string.IsNullOrWhiteSpace(userName) ? null : userName;
        Core = new CoreClient(http);
        Work = new WorkClient(http);
        Tests = new TestClient(http);
        Pipelines = new PipelinesClient(http);
        Approvals = new ApprovalsClient(http);
        Avatars = new AvatarClient(http);
        Identities = new IdentitiesClient(http);
        Search = new SearchClient(http);
        Wikis = new WikiClient(http);
        VariableGroups = new VariableGroupsClient(http);
        IdentityNames = new IdentityNames(Descriptors);

        // Every answer read through this transport teaches the session's people (the latest session on it): one listener for
        // all projects, so none of them stops another from learning.
        http.OnIdentity = Descriptors.Learn;
        http.OnSignInName = SignInNames.Learn;
    }

    public AdoHttp Http { get; }

    /// <summary>
    /// The projects the app works with on this session, the first one first; set by the app's connection service. Empty where
    /// nobody sets it (the phone app, a connection being tried): a connection is then alone.
    /// </summary>
    public IReadOnlyList<ActiveConnection> Projects { get; internal set; } = [];

    /// <summary>The turns that the lists of several projects take to be read (<see cref="Sync.ProjectPace"/>).</summary>
    internal SemaphoreSlim Turns { get; } = new(Sync.ProjectPace.ListsAtOnce);

    public AdoOrganization Organization => Http.Organization;

    /// <summary>The connection key in the snapshot store: the organisation's base URL.</summary>
    public string CacheKey => Organization.BaseUri.AbsoluteUri;

    public CoreClient Core { get; }

    public WorkClient Work { get; }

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

    /// <summary>The wikis and their pages.</summary>
    public WikiClient Wikis { get; }

    /// <summary>The variable groups of a project's Library.</summary>
    public VariableGroupsClient VariableGroups { get; }

    /// <summary>The subject descriptors learned from the answers read in this session (see <see cref="PersonDescriptors"/>).</summary>
    public PersonDescriptors Descriptors { get; } = new();

    /// <summary>The sign-in names learned from the answers read in this session, for a person's card (see <see cref="PersonSignInNames"/>).</summary>
    public PersonSignInNames SignInNames { get; } = new();

    /// <summary>The mentions last cut or copied in this session.</summary>
    public MentionClip MentionClip { get; } = new();

    /// <summary>The names of people read by id in this session, for person mentions (see <see cref="People.IdentityNames"/>).</summary>
    public IdentityNames IdentityNames { get; }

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

    /// <summary>
    /// The signed-in user's identity id (votes, "created by me", "needs my review"): the saved one, else
    /// <see cref="GetSignedInUserAsync"/>'s.
    /// </summary>
    public async Task<Guid> GetUserIdAsync(CancellationToken cancellationToken = default) =>
        UserId is { } known ? known : (await GetSignedInUserAsync(cancellationToken)).Id;

    /// <summary>
    /// Who is signed in, from <c>connectionData</c>: asked once and kept for the session (one request shared by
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
