using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>Where the saved connection stands.</summary>
public enum ConnectionState
{
    /// <summary>No connection saved (or its token is gone): the app shows Connect.</summary>
    NotConnected,

    /// <summary>A connection is loaded and its token is being checked.</summary>
    Checking,

    /// <summary>The token was accepted.</summary>
    Connected,

    /// <summary>The check failed; <see cref="ConnectionService.Error"/> says why. Cached data still shows.</summary>
    Failed,
}

/// <summary>
/// The app's connection to Azure DevOps: loads the saved one (settings plus the token from the OS credential
/// store), checks it, saves a new one and disconnects. The token goes only to <see cref="ISecretStore"/>; one of the Azure
/// CLI goes nowhere, and only is in <see cref="CliSignIn"/>.
/// </summary>
public sealed partial class ConnectionService : ObservableObject
{
    private readonly SettingsStore _settings;
    private readonly ISecretStore _secrets;
    private readonly SyncEngine _sync;
    private readonly HttpClient _httpClient;
    private readonly AdoHttpOptions _options;
    private readonly IAppLog _log;
    private IReadOnlyList<ActiveConnection> _others = [];

    /// <summary>How many projects of the organisation the app works with at most.</summary>
    public const int MaxProjects = ProjectLimit.Most;

    public ConnectionService(SettingsStore settings, ISecretStore secrets, SyncEngine sync, HttpClient httpClient, AdoHttpOptions? options = null, IAppLog? log = null, IAzureCli? cli = null)
    {
        _log = log ?? NullAppLog.Instance;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _sync = sync ?? throw new ArgumentNullException(nameof(sync));
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options ?? new AdoHttpOptions();
        TokenAccess = new TokenAccess(() => Primary, sync.Store, sync.Time);
        AzureCli = new AzureCliSignIn(cli ?? new NoAzureCli(), httpClient, _options, sync.Time, _log);
    }

    /// <summary>Signing in with the Azure CLI, for a connection that is not saved yet.</summary>
    public AzureCliSignIn AzureCli { get; }

    /// <summary>The connection's sign-in with the Azure CLI, or null while it has an access token.</summary>
    public AzureCliCredential? CliSignIn { get; private set; }

    /// <summary>What the app has seen the token do ("Check the token", writes); forgotten with the token or the cache.</summary>
    public TokenAccess TokenAccess { get; }

    private readonly Dictionary<ProjectKey, StoredLifetime> _stored = [];

    /// <summary>Raised when the connection was replaced or removed; pages bound to the old one are dropped.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised when a project was added or removed (<see cref="AddProject"/>, <see cref="RemoveProjectAsync"/>), shows more or less
    /// than before (<see cref="SetFollow"/>), or, beside the first, got another profile (<see cref="ApplyProfile"/>). The other
    /// projects' connections are the same objects as before, so their pages and tabs stay; <see cref="Changed"/> is not raised.
    /// </summary>
    public event EventHandler<ProjectsChange>? ProjectsChanged;

    /// <summary>
    /// The connection's project, or null while there is none: for what belongs to the app or to the page shown. What belongs
    /// to a row, a tab or a list uses that row's own connection, never this one.
    /// </summary>
    [ObservableProperty]
    public partial ActiveConnection? Primary { get; private set; }

    /// <summary>What the projects share, or null without a connection.</summary>
    public OrganisationSession? Session => Primary?.Session;

    /// <summary>
    /// Every project the app works with, all on <see cref="Session"/>: <see cref="Primary"/> first; empty without a
    /// connection. Others are added in Settings › Connection or from a link's notice (<see cref="AddLinkedProject"/>).
    /// </summary>
    public IReadOnlyList<ActiveConnection> Projects => Primary is { } first ? [first, .. _others] : [];

    /// <summary>
    /// The connection as it is now of the project that <paramref name="connection"/> is of, or null when the app no longer
    /// works with it. Another object than <paramref name="connection"/> means that it was replaced (a token, a team, a
    /// profile): what was checked with the old one is checked again, or not sent.
    /// </summary>
    public ActiveConnection? Now(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Projects.FirstOrDefault(p => p.Key == connection.Key);
    }

    /// <summary>
    /// The connection an item is read and written with: the first project's when it names none, else its project's. Null without
    /// a connection, and for a project the app does not work with (any more).
    /// </summary>
    public ActiveConnection? Of(Items.ItemRef item) =>
        item.Project is { } project ? Projects.FirstOrDefault(p => p.ProjectId == project) : Primary;

    [ObservableProperty]
    public partial ConnectionState State { get; private set; }

    /// <summary>The signed-in user's display name: from the last check, or saved from the one before.</summary>
    [ObservableProperty]
    public partial string? SignedInAs { get; private set; }

    /// <summary>The signed-in user's subject descriptor, what their picture is read by: from the last check, or saved.</summary>
    [ObservableProperty]
    public partial string? SignedInDescriptor { get; private set; }

    /// <summary>Why the last check failed, or why the saved connection could not be loaded.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>The check started by <see cref="VerifyAsync"/>, for screenshots to wait on.</summary>
    public Task Verification { get; private set; } = Task.CompletedTask;

    public string SecretStoreDescription => _secrets.Description;

    public static string SecretKey(AdoOrganization organization)
    {
        ArgumentNullException.ThrowIfNull(organization);
        return $"pat/{organization.Name.ToLowerInvariant()}";
    }

    /// <summary>Whether two organisations are the same one, whichever URL form each was written in.</summary>
    public static bool IsSameOrganization(AdoOrganization a, AdoOrganization b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return string.Equals(SecretKey(a), SecretKey(b), StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="organization"/> is the saved connection's organisation and its token is in the secret
    /// store, or it signs in with the Azure CLI, so it can be connected to and saved without a token being typed again.
    /// </summary>
    public bool HasSavedToken(AdoOrganization organization) =>
        (CliSignIn is not null && Primary is { } connection && IsSameOrganization(connection.Organization, organization)) || ReadSavedToken(organization) is not null;

    /// <summary>A transport for <paramref name="organization"/> with <paramref name="token"/>, for the Connect screen's checks.</summary>
    public AdoHttp CreateHttp(AdoOrganization organization, string token) =>
        CreateHttp(organization, new PatCredential(token));

    private AdoHttp CreateHttp(AdoOrganization organization, IAdoCredential credential) => new(_httpClient, organization, credential, _options);

    /// <summary>Loads the saved connection, if any. Returns whether there is one to use.</summary>
    public bool LoadSaved()
    {
        var saved = _settings.Current.Connection;
        if (saved is null)
        {
            return false;
        }

        if (!AdoOrganization.TryParse(saved.OrganizationUrl, out var organization, out var urlError))
        {
            Error = $"The saved organisation URL is not valid ({urlError}). Connect again.";
            return false;
        }

        IAdoCredential credential;
        if (saved.SignIn is { Kind: AdoSignIn.AzureCli } signIn)
        {
            credential = CliSignIn = AzureCli.Create(organization, signIn.Tenant, saved.UserId);
        }
        else
        {
            string? token;
            try
            {
                token = _secrets.Read(SecretKey(organization));
            }
            catch (SecretStoreException ex)
            {
                Error = ex.Message;
                return false;
            }

            if (string.IsNullOrEmpty(token))
            {
                Error = $"No sign-in for {organization.Name} is stored on this computer. Connect again and choose how to sign in.";
                return false;
            }

            credential = new PatCredential(token);
        }

        var session = new OrganisationSession(CreateHttp(organization, credential), saved.UserId, saved.UserDescriptor, saved.SignedInAs);
        Use(
            new ActiveConnection(session, saved.Project, saved.ProjectId, saved.Team, saved.TeamId, saved.Profile) { Memory = new SessionMemory { Time = _sync.Time }, Stored = StoredOf(session, saved.ProjectId) },
            Others(session, saved.ProjectId, saved.MoreProjects));
        SignedInAs = saved.SignedInAs;
        SignedInDescriptor = saved.UserDescriptor;
        State = ConnectionState.Checking;
        Error = null;
        return true;
    }

    /// <summary>Checks the token in the background (who am I) and keeps the name it returns.</summary>
    public Task VerifyAsync(CancellationToken cancellationToken = default)
    {
        if (Primary is not { } connection)
        {
            return Task.CompletedTask;
        }

        Verification = VerifyCoreAsync(connection, cancellationToken);
        return Verification;
    }

    /// <summary>
    /// Saves a checked connection: the token to the OS credential store, the rest to settings. An empty
    /// <paramref name="token"/> keeps the way the same organisation is signed in to now (<see cref="HasSavedToken"/>);
    /// without one it throws <see cref="SecretStoreException"/>. With <paramref name="azureCli"/>, which this service owns once it
    /// is saved, the token stored before is removed, after the connection is in place. Replaces the
    /// current connection and raises <see cref="Changed"/>. Moving to another organisation then, and only once the new
    /// connection is in place, removes the old one's token and, after stopping its sync sources, its cached snapshots, as
    /// <see cref="DisconnectAsync"/> does: a save that fails leaves the old connection as it was. Returns what of the old
    /// one could not be removed, in a sentence, or null.
    /// The organisation's other projects stay, now with this token. One of them that is saved here as the first changes
    /// places with the one before: it keeps its own profile when none is given (<see cref="ConnectionProfile.None"/> is one given, and empty), and the one before is one of the others with
    /// its own, as <paramref name="before"/> says or else as it is.
    /// </summary>
    public async Task<string?> SaveAsync(
        AdoOrganization organization,
        string? token,
        string project,
        Guid projectId,
        string team,
        Guid teamId,
        string? signedInAs,
        Guid? userId = null,
        ConnectionProfile? profile = null,
        string? profileDocument = null,
        SavedProject? before = null,
        AzureCliCredential? azureCli = null)
    {
        ArgumentNullException.ThrowIfNull(organization);
        var typed = string.IsNullOrWhiteSpace(token) || azureCli is not null ? null : token.Trim();
        var cliBefore = CliSignIn;
        var cli = azureCli ?? (typed is null ? CliFor(organization, userId) : null);
        IAdoCredential credential = cli ?? (IAdoCredential)new PatCredential(typed ?? ReadSavedToken(organization)
            ?? throw new SecretStoreException($"No saved token for {organization.Name}: paste your personal access token."));
        var previous = Primary?.Organization
            ?? (_settings.Current.Connection is { } saved && AdoOrganization.TryParse(saved.OrganizationUrl, out var parsed, out _) ? parsed : null);
        if (typed is not null)
        {
            var isNewToken = !string.Equals(typed, ReadSavedToken(organization), StringComparison.Ordinal);
            _secrets.Write(SecretKey(organization), typed);
            if (isNewToken)
            {
                await TokenAccess.ForgetStoredAsync(organization.BaseUri.AbsoluteUri);
            }
        }

        var saidBefore = _settings.Current.Connection;
        var others = previous is not null && IsSameOrganization(previous, organization) ? Entries(saidBefore) : null;
        if (others?.FirstOrDefault(p => p.ProjectId == projectId) is { } listed)
        {
            before = before?.ProjectId == saidBefore!.ProjectId ? before : SavedProject.Create(
                saidBefore.Project, saidBefore.ProjectId, saidBefore.Team, saidBefore.TeamId, ProjectFollow.Everything, saidBefore.Profile, saidBefore.ProfileDocument);
            others = [.. others.Select(p => p.ProjectId == projectId ? before : p)];
            if (profile is null)
            {
                (profile, profileDocument) = (listed.Profile, listed.ProfileDocument);
            }
        }

        // The descriptor is kept when the same person saves again; else the next check fills it in.
        var descriptor = saidBefore is not null && userId is not null && saidBefore.UserId == userId
            && previous is not null && previous.BaseUri == organization.BaseUri
            ? saidBefore.UserDescriptor
            : null;
        try
        {
            _settings.Update(s => s with
            {
                Connection = SavedConnection.Create(organization.BaseUri.AbsoluteUri, project, projectId, team, teamId, signedInAs, userId, profile, descriptor, profileDocument) with
                {
                    MoreProjects = others,
                    SignIn = cli is null ? null : new SavedSignIn(cli.SignIn, cli.Tenant),
                },

                // The runs hidden without a project are the one's that was the first until now.
                PipelineRuns = saidBefore is not null && saidBefore.ProjectId != projectId
                    ? s.PipelineRuns?.WithHiddenRunsOf(new ProjectKey(saidBefore.OrganizationUrl, saidBefore.ProjectId))
                    : s.PipelineRuns,
            });
        }
        catch when (previous is null || !IsSameOrganization(previous, organization) || (typed is not null && cliBefore is not null))
        {
            // Not saved, so nothing would ever read or remove this token.
            try
            {
                _secrets.Delete(SecretKey(organization));
            }
            catch (SecretStoreException)
            {
                // Why the save failed is what to tell, not this.
                _log.Warning("connection", "The token of a connection that was not saved could not be removed from the secret store.");
            }

            throw;
        }

        var session = new OrganisationSession(CreateHttp(organization, credential), userId, descriptor, signedInAs);
        CliSignIn = cli;
        Use(
            new ActiveConnection(session, project, projectId, team, teamId, profile) { Memory = MemoryOf(session, projectId, userId), Stored = StoredOf(session, projectId) },
            Others(session, projectId, others));
        SignedInAs = signedInAs;
        SignedInDescriptor = descriptor;
        State = ConnectionState.Connected;
        Error = null;
        if (previous is not null && previous.BaseUri != organization.BaseUri)
        {
            End(previous.BaseUri.AbsoluteUri);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        if (cliBefore != cli)
        {
            cliBefore?.Dispose();
        }

        var left = azureCli is null ? null : await RemoveTokenAsync(organization);
        return previous is not null && previous.BaseUri != organization.BaseUri ? await RemoveAsync(previous, organization) ?? left : left;
    }

    // The sign-in kept when the organisation is saved again without another way: itself, or one for its other address.
    private AzureCliCredential? CliFor(AdoOrganization organization, Guid? userId) =>
        CliSignIn is not { } cli || Primary is not { } first || !IsSameOrganization(first.Organization, organization) ? null
        : first.Organization.BaseUri == organization.BaseUri ? cli
        : AzureCli.Create(organization, cli.Tenant, userId);

    // The organisation's access token, and what was seen of it, once it is signed in to with the Azure CLI.
    private async Task<string?> RemoveTokenAsync(AdoOrganization organization)
    {
        await TokenAccess.ForgetStoredAsync(organization.BaseUri.AbsoluteUri);
        try
        {
            _secrets.Delete(SecretKey(organization));
            return null;
        }
        catch (SecretStoreException)
        {
            return $"You are connected with your Azure CLI sign-in, but the access token for {organization.Name} could not be removed: remove it from {_secrets.Description} yourself.";
        }
    }

    // What is stored of the organisation left, the token first. The new connection is in use whatever fails here.
    private async Task<string?> RemoveAsync(AdoOrganization left, AdoOrganization now)
    {
        var kept = new List<string>();
        if (!IsSameOrganization(left, now))
        {
            try
            {
                _secrets.Delete(SecretKey(left));
            }
            catch (SecretStoreException)
            {
                kept.Add($"its token (remove it from {_secrets.Description} yourself)");
            }
        }

        var cacheKey = left.BaseUri.AbsoluteUri;
        try
        {
            ForgetHiddenRuns(cacheKey);
            ForgetChosenWikis(cacheKey);
            await _sync.StopConnectionAsync(cacheKey);
            await _sync.Store.DeleteConnectionAsync(cacheKey);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning("connection", $"The lists of the connection before could not be removed: {ex.GetType().Name}.");
            kept.Add("its stored lists");
        }

        return kept.Count == 0 ? null : $"You are connected to {now.Name}, but this of {left.Name} could not be removed from this computer: {WordText.Join(kept)}.";
    }

    /// <summary>The saved connection while it cannot be used (its token is gone): Connect asks for a token for it. Else null.</summary>
    public SavedConnection? WithoutToken => Primary is null ? _settings.Current.Connection : null;

    /// <summary>The text of the profile the connection was given (imported or applied), or null: see <see cref="SavedConnection.ProfileDocument"/>.</summary>
    public string? ProfileDocument => Primary is null ? null : _settings.Current.Connection?.ProfileDocument;

    /// <summary>
    /// Applies a profile to <paramref name="project"/>, one of <see cref="Projects"/>, as an import does but with no project or
    /// team to switch: its sections and its text are saved with that project alone (its team, how much of it shows, the other
    /// projects, the token and the cache stay), then it is put in place again as a new <see cref="ActiveConnection"/> with them.
    /// For the first project <see cref="Changed"/> is raised, so everything tied to the connection loads afresh; for one beside
    /// it <see cref="ProjectsChanged"/>, and what is open of the others stays. A profile is local configuration: nothing is
    /// sent to Azure DevOps. For a project the app does not work with (any more) it does nothing and returns false.
    /// </summary>
    public bool ApplyProfile(ProjectKey project, ConnectionProfile profile, string? document)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(profile);
        if (Primary is not { } first || _settings.Current.Connection is not { } saved || Projects.FirstOrDefault(p => p.Key == project) is not { } before)
        {
            return false;
        }

        if (ReferenceEquals(before, first))
        {
            _settings.Update(s => s with
            {
                Connection = SavedConnection.Create(
                    saved.OrganizationUrl, saved.Project, saved.ProjectId, saved.Team, saved.TeamId, saved.SignedInAs, saved.UserId,
                    profile, saved.UserDescriptor, document) with
                { MoreProjects = saved.MoreProjects, SignIn = saved.SignIn },
            });
            UseAgain(first, profile);
            return true;
        }

        ChangeEntry(project, p => SavedProject.Create(p.Project, p.ProjectId, p.Team, p.TeamId, p.Follow, profile, document));
        var now = Again(before, before.Session, profile);
        UseOthers([.. _others.Select(p => p.Key == project ? now : p)]);
        ProjectsChanged?.Invoke(this, new ProjectsChange.Replaced(before, now));
        return true;
    }

    // Changes the saved entry of one project beside the first; the others and the first are written as they were.
    private void ChangeEntry(ProjectKey project, Func<SavedProject, SavedProject> change) =>
        _settings.Update(s => s.Connection is { MoreProjects: not null } saved
            ? s with { Connection = saved with { MoreProjects = [.. (Entries(saved) ?? []).Select(p => p.ProjectId == project.ProjectId ? change(p) : p)] } }
            : s);

    /// <summary>
    /// Works with another project of the organisation too: saved beside the first and put on its <see cref="Session"/>, so
    /// it has the same token and nothing is asked of Azure DevOps. The projects there stay as they are
    /// (<see cref="ProjectsChanged"/>). Its connection, or null when it was not added: there is no connection, it is one of
    /// the projects already, or there are <see cref="MaxProjects"/>.
    /// </summary>
    public ActiveConnection? AddProject(SavedProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (Primary is not { } first || _settings.Current.Connection is null || Projects.Count >= MaxProjects
            || Others(first.Session, first.ProjectId, [project]) is not [var added] || Now(added) is not null)
        {
            return null;
        }

        _settings.Update(s => s.Connection is { } saved
            ? s with { Connection = saved with { MoreProjects = [.. (Entries(saved) ?? []).Where(p => p.ProjectId != project.ProjectId), project] } }
            : s);
        UseOthers([.. _others, added]);
        ProjectsChanged?.Invoke(this, new ProjectsChange.Added(added));
        return added;
    }

    /// <summary>
    /// How much of <paramref name="project"/> the app shows, saved. Its connection stays the same object, so what is open of it
    /// stays open. False when nothing changed: the first project always shows everything.
    /// </summary>
    public bool SetFollow(ProjectKey project, ProjectFollow follow)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (_others.FirstOrDefault(p => p.Key == project) is not { } changed || changed.Follow == follow)
        {
            return false;
        }

        ChangeEntry(project, p => p with { Follow = follow });
        changed.Follow = follow;
        ProjectsChanged?.Invoke(this, new ProjectsChange.FollowChanged(changed));
        return true;
    }

    /// <summary>The saved entry of a project the app works with beside the first, or null.</summary>
    public SavedProject? Listed(Guid projectId) =>
        _others.Any(p => p.ProjectId == projectId) ? Entries(_settings.Current.Connection)?.FirstOrDefault(p => p.ProjectId == projectId) : null;

    /// <summary>
    /// The projects and teams the app works with once <see cref="SaveAsync"/> has made <paramref name="projectId"/> the first:
    /// it, and the others that stay beside it, which the first of now is one of only when it changes places with one of them.
    /// </summary>
    public IReadOnlyList<(Guid ProjectId, Guid TeamId)> PlacesAfter(Uri organization, Guid projectId, Guid teamId)
    {
        var places = new List<(Guid ProjectId, Guid TeamId)> { (projectId, teamId) };
        if (Primary is { } first && first.Organization.BaseUri == organization)
        {
            var isListed = _others.Any(p => p.ProjectId == projectId);
            places.AddRange(Projects.Where(p => p.ProjectId != projectId && (isListed || !ReferenceEquals(p, first))).Select(p => (p.ProjectId, p.TeamId)));
        }

        return places;
    }

    // The saved other projects, without the empty entries a file written by hand can hold; null for none.
    private static List<SavedProject>? Entries(SavedConnection? saved) => saved?.MoreProjects?.OfType<SavedProject>().ToList() is { Count: > 0 } entries ? entries : null;

    /// <summary>
    /// Stops working with <paramref name="project"/>: its entry in the settings goes, its sync sources are stopped, and then
    /// its lists are deleted from this computer. The other projects, the token and what is stored for the organisation stay,
    /// and so do the choices kept for the project in the settings, as after <see cref="DisconnectAsync"/>, but for the pipeline
    /// runs hidden and the wiki chosen in it. The first project
    /// is not removed this way (disconnect, or connect to another), and a project not worked with is no error. Returns what
    /// could not be deleted, in a sentence, or null.
    /// </summary>
    public async Task<string?> RemoveProjectAsync(ProjectKey project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (_others.FirstOrDefault(p => p.Key == project) is not { } removed)
        {
            return null;
        }

        _settings.Update(s => s.Connection is { MoreProjects: not null } connection
            ? s with { Connection = connection with { MoreProjects = (Entries(connection) ?? []).Where(p => p.ProjectId != project.ProjectId).ToList() is { Count: > 0 } left ? left : null } }
            : s);
        if (_settings.Current.PipelineRuns?.HiddenRuns is not null)
        {
            _settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions.WithoutHiddenRuns(project) });
        }

        if (_settings.Current.Wiki is not null)
        {
            _settings.Update(s => s with { Wiki = s.Wiki?.Without(project) });
        }

        if (_settings.Current.MoreAccess is not null)
        {
            _settings.Update(s => s with { MoreAccess = s.MoreAccess?.Where(a => a?.ProjectId != project.ProjectId).ToList() is { Count: > 0 } left ? left : null });
        }

        UseOthers([.. _others.Where(p => p.Key != project)]);
        removed.Stored.IsRemoved = true;
        End(project);
        ProjectsChanged?.Invoke(this, new ProjectsChange.Removed(removed));
        try
        {
            await _sync.StopProjectAsync(project);
            await _sync.Store.DeleteProjectAsync(project);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning("connection", $"The lists of a removed project could not be deleted: {ex.GetType().Name}.");
            return $"{removed.Project} was removed, but its stored lists could not be deleted from this computer.";
        }
    }

    /// <summary>
    /// Whether <paramref name="text"/> holds the token of the current connection, so a profile that would carry it
    /// is refused before it is applied or exported. The token itself never leaves the service.
    /// </summary>
    public bool ContainsSavedToken(string? text)
    {
        if (string.IsNullOrEmpty(text) || Primary is not { } connection)
        {
            return false;
        }

        return CliSignIn?.IsIn(text) == true || ReadSavedToken(connection.Organization) is { Length: >= 4 } token && text.Contains(token, StringComparison.Ordinal);
    }

    /// <summary>
    /// Removes the token, the saved connection and its cached snapshots from this computer. The connection's
    /// sync sources are stopped first, so a refresh in flight cannot write a snapshot back after the delete.
    /// Snapshots of other connections stay.
    /// </summary>
    public async Task DisconnectAsync()
    {
        var connection = Primary;
        var saved = _settings.Current.Connection;
        var organization = connection?.Organization
            ?? (saved is not null && AdoOrganization.TryParse(saved.OrganizationUrl, out var parsed, out _) ? parsed : null);
        if (organization is not null)
        {
            // The token first: nothing that fails after it (a full disk, a locked database) leaves it on the computer.
            _secrets.Delete(SecretKey(organization));
        }

        try
        {
            if (organization is not null)
            {
                var cacheKey = organization.BaseUri.AbsoluteUri;
                End(cacheKey);
                await _sync.StopConnectionAsync(cacheKey);
                await TokenAccess.ForgetAsync(() => _sync.Store.DeleteConnectionAsync(cacheKey));
                ForgetHiddenRuns(cacheKey);
                ForgetChosenWikis(cacheKey);
            }
        }
        finally
        {
            _settings.Update(s => s with { Connection = null });
            Use(null, []);
            CliSignIn?.Dispose();
            CliSignIn = null;
            SignedInAs = null;
            SignedInDescriptor = null;
            State = ConnectionState.NotConnected;
            Error = null;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Deletes the current connection's cached data and loads it all again: its sync sources are stopped first (so a
    /// refresh in flight cannot write a snapshot back), then its snapshots and pictures are deleted, then
    /// <paramref name="clearMore"/> runs with the connection's cache key (the avatar memory), and last the connection is
    /// put in place again as a new <see cref="ActiveConnection"/> with the same token, organisation, project and team:
    /// <see cref="Changed"/> recreates the pages tied to it, whose new sources start from nothing. The token, the saved
    /// connection and the settings stay. Without a connection it does nothing.
    /// </summary>
    public async Task ClearCachedDataAsync(Func<string, Task>? clearMore = null)
    {
        if (Primary is not { } connection)
        {
            return;
        }

        var cacheKey = connection.CacheKey;
        End(cacheKey);
        await _sync.StopConnectionAsync(cacheKey);
        await TokenAccess.ForgetAsync(() => _sync.Store.DeleteConnectionAsync(cacheKey));
        ForgetHiddenRuns(cacheKey);
        if (clearMore is not null)
        {
            await clearMore(cacheKey);
        }

        if (!ReferenceEquals(connection, Primary))
        {
            return;
        }

        UseAgain(connection, connection.Profile);
    }

    // The same for every connection the project has had since the last deletion, so End reaches the replaced ones too.
    private StoredLifetime StoredOf(OrganisationSession session, Guid projectId)
    {
        var key = new ProjectKey(session.CacheKey, projectId);
        return _stored.TryGetValue(key, out var stored) ? stored : _stored[key] = new StoredLifetime();
    }

    // A read on its way stores nothing any more: what is stored for the project is about to be deleted.
    private void End(ProjectKey project)
    {
        if (_stored.Remove(project, out var stored))
        {
            stored.End();
        }
    }

    // The same for every project of the organisation, also one left since.
    private void End(string organisation)
    {
        foreach (var project in _stored.Keys.Where(p => p.Organisation == organisation).ToList())
        {
            End(project);
        }
    }

    // The others first: who hears that Primary changed finds the projects that belong to it.
    private void Use(ActiveConnection? first, IReadOnlyList<ActiveConnection> others)
    {
        first?.Session.Projects = [first, .. others];
        _others = others;
        Primary = first;
    }

    private void UseOthers(IReadOnlyList<ActiveConnection> others)
    {
        _others = others;
        Session?.Projects = Projects;
    }

    // Every project again on a new session over the same transport: a session starts with nobody learned, and the transport
    // tells only the last one made about people, so a project left on the old one would learn no more.
    private void UseAgain(ActiveConnection first, ConnectionProfile profile)
    {
        var session = new OrganisationSession(first.Http, first.UserId, first.UserDescriptor, first.UserName);
        Use(Again(first, session, profile), [.. _others.Select(p => Again(p, session, p.Profile))]);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The project's connection put in place again: what it has learned and stored stays with it.
    private ActiveConnection Again(ActiveConnection of, OrganisationSession session, ConnectionProfile profile) =>
        new(session, of.Project, of.ProjectId, of.Team, of.TeamId, profile) { Memory = of.Memory, Follow = of.Follow, IsFirst = of.IsFirst, Stored = StoredOf(session, of.ProjectId) };

    // The saved projects beside the first, without what a file written by hand could hold: one without a name or an id, one
    // twice, the first again, or too many.
    private List<ActiveConnection> Others(OrganisationSession session, Guid first, IReadOnlyList<SavedProject>? saved) =>
    [
        .. (saved ?? [])
            .Where(p => p is not null && p.ProjectId != Guid.Empty && p.ProjectId != first && !string.IsNullOrWhiteSpace(p.Project) && !string.IsNullOrWhiteSpace(p.Team))
            .DistinctBy(p => p.ProjectId)
            .Take(MaxProjects - 1)
            .Select(p => new ActiveConnection(session, p.Project, p.ProjectId, p.Team, p.TeamId, p.Profile)
            {
                Memory = MemoryOf(session, p.ProjectId, session.UserId),
                Follow = p.Follow,
                IsFirst = false,
                Stored = StoredOf(session, p.ProjectId),
            }),
    ];

    // What was sent and answered in the project stays known when the same person's connection to it is replaced.
    private SessionMemory MemoryOf(OrganisationSession session, Guid projectId, Guid? userId) =>
        Projects.FirstOrDefault(p => p.Organization.BaseUri == session.Organization.BaseUri && p.ProjectId == projectId && p.UserId == userId)?.Memory
            ?? new SessionMemory { Time = _sync.Time };

    // The runs hidden from My work are of this connection's cached lists: they go with them.
    private void ForgetHiddenRuns(string cacheKey)
    {
        if (_settings.Current.PipelineRuns?.HiddenRuns is not null)
        {
            _settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions.WithoutHiddenRuns(cacheKey) });
        }
    }

    // Which wiki the Wiki page shows in each project of an organisation the app no longer works with.
    private void ForgetChosenWikis(string cacheKey)
    {
        if (_settings.Current.Wiki is not null)
        {
            _settings.Update(s => s with { Wiki = s.Wiki?.Without(cacheKey) });
        }
    }

    private string? ReadSavedToken(AdoOrganization organization)
    {
        ArgumentNullException.ThrowIfNull(organization);
        var saved = Primary?.Organization
            ?? (_settings.Current.Connection is { } connection && AdoOrganization.TryParse(connection.OrganizationUrl, out var parsed, out _) ? parsed : null);
        if (saved is null || !IsSameOrganization(saved, organization))
        {
            return null;
        }

        try
        {
            return _secrets.Read(SecretKey(organization)) is { Length: > 0 } token ? token : null;
        }
        catch (SecretStoreException)
        {
            return null;
        }
    }

    private async Task VerifyCoreAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        State = ConnectionState.Checking;
        try
        {
            var data = await connection.Core.GetConnectionDataAsync(cancellationToken);
            if (!ReferenceEquals(connection, Primary))
            {
                return;
            }

            var name = data.AuthenticatedUser.DisplayName ?? data.AuthenticatedUser.UniqueName;
            var userId = data.AuthenticatedUser.Id;
            var descriptor = string.IsNullOrWhiteSpace(data.AuthenticatedUser.SubjectDescriptor) ? null : data.AuthenticatedUser.SubjectDescriptor;
            connection.SetUserId(userId, descriptor, name);
            SignedInAs = name;
            SignedInDescriptor = connection.UserDescriptor;
            State = ConnectionState.Connected;
            Error = null;
            _log.Info("connection", $"Connection check passed for {connection.Organization.BaseUri.Host}.");
            if (_settings.Current.Connection is { } saved
                && (saved.SignedInAs != name || saved.UserId != userId || (descriptor is not null && saved.UserDescriptor != descriptor)))
            {
                _settings.Update(s => s with { Connection = saved with { SignedInAs = name, UserId = userId, UserDescriptor = descriptor ?? saved.UserDescriptor } });
            }
        }
        catch (AdoApiException ex) when (ReferenceEquals(connection, Primary))
        {
            State = ConnectionState.Failed;
            Error = ConnectionErrors.Describe(ex);
            _log.Warning("connection", $"Connection check failed for {connection.Organization.BaseUri.Host}: {LogText.Failure(ex)}");
        }
    }
}
