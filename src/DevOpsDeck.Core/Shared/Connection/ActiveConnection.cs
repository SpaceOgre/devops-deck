using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// One project of an organisation with its team and profile, and the clients to call it. What does not depend on the project
/// is its <see cref="Session"/>'s, given here too, so code that has a row's connection needs nothing else. What is kept per
/// project (leases, memory, reads shared by several lists) is kept per object of this class.
/// </summary>
public sealed class ActiveConnection
{
    /// <summary>A project on a session of its own.</summary>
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
        : this(new OrganisationSession(http, userId, userDescriptor, userName), project, projectId, team, teamId, profile)
    {
    }

    /// <summary>A project on <paramref name="session"/>, which other projects of the organisation may share.</summary>
    public ActiveConnection(OrganisationSession session, string project, Guid projectId, string team, Guid teamId, ConnectionProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        Session = session;
        Project = project;
        ProjectId = projectId;
        Team = team;
        TeamId = teamId;
        Profile = profile ?? ConnectionProfile.None;
        Key = new ProjectKey(session.CacheKey, projectId);
        Pace = new ProjectPace(this);
        Git = new GitClient(session.Http, projectId);
        WorkItems = new WorkItemsClient(session.Http, project, projectId);
        Builds = new BuildClient(session.Http, projectId);
        TeamMembers = new TeamMembers(
            session.Core,
            projectId == Guid.Empty ? project : projectId.ToString("D"),
            teamId == Guid.Empty ? team : teamId.ToString("D"),
            session.Http.Time);
    }

    /// <summary>What this project shares with the organisation's others: the transport, who is signed in, the people learned.</summary>
    public OrganisationSession Session { get; }

    /// <summary>The project's key: the one way to a key that is stored.</summary>
    public ProjectKey Key { get; }

    /// <summary>
    /// What the app remembers of this organisation and project while it runs (what was sent and answered), handed on to the
    /// connection that replaces this one for the same project and person.
    /// </summary>
    public SessionMemory Memory { get; init; } = new();

    /// <summary>
    /// The project's own address, ending in a slash (<c>https://dev.azure.com/contoso-test/Sample%20Project/</c>): every web
    /// page of the project the app opens is built from it.
    /// </summary>
    public string ProjectUrl => $"{Organization.BaseUri.AbsoluteUri}{AdoPath.Segment(Project)}/";

    public string Project { get; }

    public Guid ProjectId { get; }

    public string Team { get; }

    public Guid TeamId { get; }

    /// <summary>How much of the project the app shows; everything for the project connected first.</summary>
    public ProjectFollow Follow { get; internal set; }

    /// <summary>
    /// Whether it is the project connected first. What was stored without a project, by a version from before there could be
    /// several, is that one's.
    /// </summary>
    public bool IsFirst { get; init; } = true;

    /// <summary>What an item of this project says of it (<see cref="ItemRef.Project"/>): nothing for the first project.</summary>
    public Guid? ItemProject => IsFirst ? null : ProjectId;

    /// <summary>How often and when its lists are read beside other projects'.</summary>
    public ProjectPace Pace { get; }

    /// <summary>An item of this project.</summary>
    public ItemRef Item(string kind, string id) => new(kind, id) { Project = ItemProject };

    /// <summary>
    /// The project <paramref name="projectId"/> when the app works with it: this one, or another of the session; else null, and
    /// what is in it opens in the browser.
    /// </summary>
    public ActiveConnection? Beside(Guid projectId) =>
        projectId == ProjectId ? this : Session.Projects.FirstOrDefault(p => p.ProjectId == projectId);

    /// <inheritdoc cref="Beside(Guid)"/>
    /// <param name="project">Its name or its id, as an address or a work item writes it.</param>
    public ActiveConnection? Beside(string project) =>
        IsNamed(project) ? this : Session.Projects.FirstOrDefault(p => p.IsNamed(project));

    /// <summary>Whether <paramref name="project"/> is this project's name or id.</summary>
    public bool IsNamed(string project) =>
        string.Equals(project, Project, StringComparison.OrdinalIgnoreCase) || (Guid.TryParse(project, out var id) && id == ProjectId);

    /// <summary>
    /// Whether the app stopped working with this project while it goes on with the organisation's others. A connection that
    /// was replaced before learns of it too, unless Clear stored lists came between: that ends what the project's connections
    /// share. Being replaced alone does not make it so: what was started on it is still its own.
    /// </summary>
    public bool IsRemoved => Stored.IsRemoved;

    /// <summary>
    /// What the notification memory keeps its rows under. The first project's stay under the organisation, where every
    /// version looks for them: moved, the next start of either version would notify again of what was notified.
    /// </summary>
    public string NotificationsKey => IsFirst ? CacheKey : Key.ToString();

    /// <summary>
    /// Cancelled once what is stored for the project is being deleted: what a read on its way stores is given this, so it
    /// cannot come back after.
    /// </summary>
    public CancellationToken Ended => Stored.Ended;

    /// <summary>Shared by the project's connections until what is stored for it is deleted.</summary>
    public StoredLifetime Stored { get; init; } = new();

    /// <summary>The imported profile's sections: merge queue, pull request defaults, release rhythm.</summary>
    public ConnectionProfile Profile { get; }

    public GitClient Git { get; }

    public WorkItemsClient WorkItems { get; }

    public BuildClient Builds { get; }

    /// <summary>The team's members, read at most once on this connection (mention suggestions).</summary>
    public TeamMembers TeamMembers { get; }

    /// <inheritdoc cref="OrganisationSession.Http"/>
    public AdoHttp Http => Session.Http;

    /// <inheritdoc cref="OrganisationSession.Organization"/>
    public AdoOrganization Organization => Session.Organization;

    /// <summary>
    /// The organisation's key in the snapshot store and the settings, the same for all its projects: what is stored under it
    /// alone is the organisation's. A project's is <see cref="Key"/>.
    /// </summary>
    public string CacheKey => Session.CacheKey;

    /// <inheritdoc cref="OrganisationSession.Descriptors"/>
    public PersonDescriptors Descriptors => Session.Descriptors;

    /// <inheritdoc cref="OrganisationSession.SignInNames"/>
    public PersonSignInNames SignInNames => Session.SignInNames;

    /// <inheritdoc cref="OrganisationSession.IdentityNames"/>
    public IdentityNames IdentityNames => Session.IdentityNames;

    /// <inheritdoc cref="OrganisationSession.UserId"/>
    public Guid? UserId => Session.UserId;

    /// <inheritdoc cref="OrganisationSession.UserDescriptor"/>
    public string? UserDescriptor => Session.UserDescriptor;

    /// <inheritdoc cref="OrganisationSession.UserName"/>
    public string? UserName => Session.UserName;

    /// <inheritdoc cref="OrganisationSession.Core"/>
    public CoreClient Core => Session.Core;

    /// <inheritdoc cref="OrganisationSession.Work"/>
    public WorkClient Work => Session.Work;

    /// <inheritdoc cref="OrganisationSession.Tests"/>
    public TestClient Tests => Session.Tests;

    /// <inheritdoc cref="OrganisationSession.Pipelines"/>
    public PipelinesClient Pipelines => Session.Pipelines;

    /// <inheritdoc cref="OrganisationSession.Approvals"/>
    public ApprovalsClient Approvals => Session.Approvals;

    /// <inheritdoc cref="OrganisationSession.Avatars"/>
    public AvatarClient Avatars => Session.Avatars;

    /// <inheritdoc cref="OrganisationSession.Identities"/>
    public IdentitiesClient Identities => Session.Identities;

    /// <inheritdoc cref="OrganisationSession.Search"/>
    public SearchClient Search => Session.Search;

    /// <inheritdoc cref="OrganisationSession.Wikis"/>
    public WikiClient Wikis => Session.Wikis;

    /// <inheritdoc cref="OrganisationSession.VariableGroups"/>
    public VariableGroupsClient VariableGroups => Session.VariableGroups;

    /// <inheritdoc cref="OrganisationSession.GetUserIdAsync"/>
    public Task<Guid> GetUserIdAsync(CancellationToken cancellationToken = default) => Session.GetUserIdAsync(cancellationToken);

    /// <inheritdoc cref="OrganisationSession.GetSignedInUserAsync"/>
    public Task<SignedInUser> GetSignedInUserAsync(CancellationToken cancellationToken = default) => Session.GetSignedInUserAsync(cancellationToken);

    /// <inheritdoc cref="OrganisationSession.SetUserId"/>
    internal void SetUserId(Guid id, string? descriptor = null, string? name = null) => Session.SetUserId(id, descriptor, name);
}
