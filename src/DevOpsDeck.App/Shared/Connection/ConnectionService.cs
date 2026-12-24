using CommunityToolkit.Mvvm.ComponentModel;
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
/// store), checks it, saves a new one and disconnects. The token goes only to <see cref="ISecretStore"/>.
/// </summary>
public sealed partial class ConnectionService : ObservableObject
{
    private readonly SettingsStore _settings;
    private readonly ISecretStore _secrets;
    private readonly SyncEngine _sync;
    private readonly HttpClient _httpClient;
    private readonly AdoHttpOptions _options;
    private readonly IAppLog _log;

    public ConnectionService(SettingsStore settings, ISecretStore secrets, SyncEngine sync, HttpClient httpClient, AdoHttpOptions? options = null, IAppLog? log = null)
    {
        _log = log ?? NullAppLog.Instance;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _sync = sync ?? throw new ArgumentNullException(nameof(sync));
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options ?? new AdoHttpOptions();
        TokenAccess = new TokenAccess(() => Primary, sync.Store, sync.Time);
    }

    /// <summary>What the app has seen the token do ("Check the token", writes); forgotten with the token or the cache.</summary>
    public TokenAccess TokenAccess { get; }

    /// <summary>Raised when the connection was replaced or removed; pages bound to the old one are dropped.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The connection's project, or null while there is none: for what belongs to the app or to the page shown. What belongs
    /// to a row, a tab or a list uses that row's own connection, never this one.
    /// </summary>
    [ObservableProperty]
    public partial ActiveConnection? Primary { get; private set; }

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
    /// store, so the Connect screen can connect and save without the token being typed again.
    /// </summary>
    public bool HasSavedToken(AdoOrganization organization) => ReadSavedToken(organization) is not null;

    /// <summary>A transport for <paramref name="organization"/> with <paramref name="token"/>, for the Connect screen's checks.</summary>
    public AdoHttp CreateHttp(AdoOrganization organization, string token) =>
        new(_httpClient, organization, new PatCredential(token), _options);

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
            Error = $"No token for {organization.Name} was found in {_secrets.Description}. Connect again.";
            return false;
        }

        Primary = new ActiveConnection(
            CreateHttp(organization, token), saved.Project, saved.ProjectId, saved.Team, saved.TeamId, saved.UserId, saved.Profile, saved.UserDescriptor, saved.SignedInAs)
        {
            Memory = new SessionMemory { Time = _sync.Time },
        };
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
    /// <paramref name="token"/> keeps the token already stored for the same organisation (<see cref="HasSavedToken"/>);
    /// without one it throws <see cref="SecretStoreException"/>. Replaces the
    /// current connection and raises <see cref="Changed"/>. Moving to another organisation then, and only once the new
    /// connection is in place, removes the old one's token and, after stopping its sync sources, its cached snapshots, as
    /// <see cref="DisconnectAsync"/> does: a save that fails leaves the old connection as it was. Returns what of the old
    /// one could not be removed, in a sentence, or null.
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
        string? profileDocument = null)
    {
        ArgumentNullException.ThrowIfNull(organization);
        var typed = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        var effective = typed ?? ReadSavedToken(organization)
            ?? throw new SecretStoreException($"No saved token for {organization.Name}: paste your personal access token.");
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

        // The descriptor is kept when the same person saves again; else the next check fills it in.
        var descriptor = _settings.Current.Connection is { } before && userId is not null && before.UserId == userId
            && previous is not null && previous.BaseUri == organization.BaseUri
            ? before.UserDescriptor
            : null;
        try
        {
            _settings.Update(s => s with
            {
                Connection = SavedConnection.Create(organization.BaseUri.AbsoluteUri, project, projectId, team, teamId, signedInAs, userId, profile, descriptor, profileDocument),
            });
        }
        catch when (previous is null || !IsSameOrganization(previous, organization))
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

        var memory = Primary is { } old && old.Organization.BaseUri == organization.BaseUri && old.ProjectId == projectId && old.UserId == userId
            ? old.Memory
            : new SessionMemory { Time = _sync.Time };
        Primary = new ActiveConnection(CreateHttp(organization, effective), project, projectId, team, teamId, userId, profile, descriptor, signedInAs)
        {
            Memory = memory,
        };
        SignedInAs = signedInAs;
        SignedInDescriptor = descriptor;
        State = ConnectionState.Connected;
        Error = null;
        Changed?.Invoke(this, EventArgs.Empty);
        return previous is not null && previous.BaseUri != organization.BaseUri ? await RemoveAsync(previous, organization) : null;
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
    /// Applies a profile to the current connection, as an import for the same organisation does but with no project or
    /// team to switch: its sections and its text are saved with the connection (the organisation, project, team, token
    /// and cache stay), then the connection is put in place again as a new <see cref="ActiveConnection"/> with them and
    /// <see cref="Changed"/> is raised, so pages that need a section appear or go and the pages tied to the connection load
    /// afresh. A profile is local configuration: nothing is sent to Azure DevOps. Without a connection it does nothing
    /// and returns false.
    /// </summary>
    public bool ApplyProfile(ConnectionProfile profile, string? document)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (Primary is not { } connection || _settings.Current.Connection is not { } saved)
        {
            return false;
        }

        _settings.Update(s => s with
        {
            Connection = SavedConnection.Create(
                saved.OrganizationUrl, saved.Project, saved.ProjectId, saved.Team, saved.TeamId, saved.SignedInAs, saved.UserId,
                profile, saved.UserDescriptor, document),
        });
        Primary = new ActiveConnection(
            connection.Http,
            connection.Project,
            connection.ProjectId,
            connection.Team,
            connection.TeamId,
            connection.UserId,
            profile,
            connection.UserDescriptor,
            connection.UserName)
        {
            Memory = connection.Memory,
        };
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="text"/> holds the saved token of the current connection, so a profile that would carry it
    /// is refused before it is applied or exported. The token itself never leaves the service.
    /// </summary>
    public bool ContainsSavedToken(string? text)
    {
        if (string.IsNullOrEmpty(text) || Primary is not { } connection)
        {
            return false;
        }

        return ReadSavedToken(connection.Organization) is { Length: >= 4 } token && text.Contains(token, StringComparison.Ordinal);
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
                await _sync.StopConnectionAsync(cacheKey);
                await TokenAccess.ForgetAsync(() => _sync.Store.DeleteConnectionAsync(cacheKey));
                ForgetHiddenRuns(cacheKey);
            }
        }
        finally
        {
            _settings.Update(s => s with { Connection = null });
            Primary = null;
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

        Primary = new ActiveConnection(
            connection.Http,
            connection.Project,
            connection.ProjectId,
            connection.Team,
            connection.TeamId,
            connection.UserId,
            connection.Profile,
            connection.UserDescriptor,
            connection.UserName)
        {
            Memory = connection.Memory,
        };
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The runs hidden from My work are of this connection's cached lists: they go with them.
    private void ForgetHiddenRuns(string cacheKey)
    {
        if (_settings.Current.PipelineRuns?.HiddenRuns is not null)
        {
            _settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions.WithoutHiddenRuns(cacheKey) });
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
