using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.People;

/// <summary>The connection's team as read: its members, or that they could not be read.</summary>
public sealed record TeamMembersRead(IReadOnlyList<IdentityRef> Members, bool Failed);

/// <summary>
/// The members of the connection's team (Teams - Get Team Members With Extended Properties), for mention suggestions:
/// read the first time they are asked for, one page of <see cref="Top"/>, and the answer kept for the connection. A
/// refusal (the token, its scopes) is kept too; any other failure is tried again the next time they are asked for, and not
/// before the time is over that Azure DevOps asks to wait. No Avalonia types.
/// </summary>
public sealed class TeamMembers(CoreClient core, string project, string team, TimeProvider time)
{
    /// <summary>The most members read.</summary>
    public const int Top = 500;

    // How long to wait when Azure DevOps asks for it and does not say how long.
    private static readonly TimeSpan _unsaid = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private Task<TeamMembersRead>? _read;
    private DateTimeOffset? _againFrom;

    /// <summary>The team; a failure is logged and given as an empty, failed read.</summary>
    public Task<TeamMembersRead> ReadAsync(IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        lock (_gate)
        {
            if (_read is null || (_read.IsCompleted && _againFrom <= time.GetUtcNow()))
            {
                _againFrom = null;
                _read = LoadAsync(log);
            }

            return _read;
        }
    }

    private async Task<TeamMembersRead> LoadAsync(IAppLog log)
    {
        if (string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(team))
        {
            return new TeamMembersRead([], true);
        }

        try
        {
            // Shared by every dialog of the connection, so no caller's token stops it.
            var members = await core.ListTeamMembersAsync(project, team, Top, CancellationToken.None);
            return new TeamMembersRead([.. members.Select(m => m.Identity).OfType<IdentityRef>()], false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _againFrom = ex switch
            {
                AdoApiException { Kind: AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden or AdoErrorKind.SignInRequired } => null,
                AdoApiException { Kind: AdoErrorKind.RateLimited, RetryAfter: var wait } => time.GetUtcNow() + (wait ?? _unsaid),
                // Any exception can arrive here, so this switch keeps its arm for the rest.
                _ => time.GetUtcNow(),
            };
            log.Warning("mentions", $"Team members for mention suggestions: {(ex is AdoApiException ado ? LogText.Failure(ado) : ex.GetType().Name)}");
            return new TeamMembersRead([], true);
        }
    }
}
