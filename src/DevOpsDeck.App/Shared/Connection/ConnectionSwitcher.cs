using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>What Connect is opened for, when it is not the plain page: another organisation, or a profile file to fill it in with.</summary>
/// <param name="ProfilePath">The profile file picked, or null.</param>
public sealed record ConnectStart(string? ProfilePath = null);

/// <summary>
/// Moves the connection to another project or team of its organisation, and applies a profile file to it: the reads that
/// find projects and teams, the question about a plan that would be lost, the save and its notice, in one place for
/// Settings and Connect. Local settings only: nothing is changed in Azure DevOps. The token never passes through here.
/// </summary>
public sealed class ConnectionSwitcher(ConnectionService connection, ActionPipeline actions, IReadOnlyList<IUnsentDraft> drafts, KeptProfile kept)
{
    private readonly ConnectionService _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    private readonly ActionPipeline _actions = actions ?? throw new ArgumentNullException(nameof(actions));
    private readonly IReadOnlyList<IUnsentDraft> _drafts = drafts ?? throw new ArgumentNullException(nameof(drafts));
    private readonly KeptProfile _kept = kept ?? throw new ArgumentNullException(nameof(kept));

    /// <summary>What the next showing of Connect starts with, taken by it (<see cref="TakeStart"/>); null: the plain page.</summary>
    public ConnectStart? Start { get; set; }

    public ConnectStart? TakeStart()
    {
        var start = Start;
        Start = null;
        return start;
    }

    /// <summary>The projects <paramref name="core"/>'s token can see, by name.</summary>
    public static async Task<IReadOnlyList<ConnectOption>> ListProjectsAsync(CoreClient core, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(core);
        var projects = new List<ConnectOption>();
        await foreach (var project in core.ListProjectsAsync(cancellationToken: cancellationToken))
        {
            if (project.State is ProjectState.WellFormed or ProjectState.Unknown)
            {
                projects.Add(new ConnectOption(project.Id, project.Name));
            }
        }

        return ByName(projects);
    }

    /// <summary>The teams of <paramref name="project"/> the token can see, by name.</summary>
    public static async Task<IReadOnlyList<ConnectOption>> ListTeamsAsync(CoreClient core, Guid project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(core);
        var teams = new List<ConnectOption>();
        await foreach (var team in core.ListTeamsAsync(project.ToString(), cancellationToken: cancellationToken))
        {
            teams.Add(new ConnectOption(team.Id, team.Name));
        }

        return ByName(teams);
    }

    /// <summary>The option named <paramref name="name"/>, ignoring case, or null.</summary>
    public static ConnectOption? Find(IEnumerable<ConnectOption> options, string? name) =>
        name is null ? null : options.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The team to start with: the one wanted, else the project's own (<c>Billing Team</c>), else the first; null without any.</summary>
    public static ConnectOption? DefaultTeam(IReadOnlyList<ConnectOption> teams, string project, string? wanted = null) =>
        Find(teams, wanted) ?? Find(teams, $"{project} Team") ?? (teams.Count > 0 ? teams[0] : null);

    /// <summary>
    /// The unsent work (a plan, work item edits) that is lost when this project and team become the first: what belongs neither
    /// to them nor to a project that stays beside them, and what the person before typed.
    /// </summary>
    public UnsentDrafts LostDrafts(Uri organization, Guid projectId, Guid teamId, bool isOtherPerson = false)
    {
        var stays = _connection.PlacesAfter(organization, projectId, teamId);
        return UnsentDrafts.Of(_drafts.Where(d => (isOtherPerson && d.IsPersonal) || !d.BelongsToAny(organization, stays)));
    }

    /// <summary>
    /// Asks before <paramref name="lost"/> are dropped (by the caller, once the switch is saved); true without any. A plan
    /// made for another project or team cannot be kept. When a team profile goes too (<paramref name="losesProfile"/>), the
    /// keyboard starts on "Keep the plan".
    /// </summary>
    public async Task<bool> MayDropAsync(UnsentDrafts lost, bool losesProfile, bool isOtherPerson = false)
    {
        ArgumentNullException.ThrowIfNull(lost);
        if (!lost.Any)
        {
            return true;
        }

        var owner = isOtherPerson && lost.All.All(d => d.IsPersonal) ? "the person signed in before" : "the current project and team";
        return await _actions.RunAsync(ActionRequest.ForLocalChoice(
            $"Discard your {lost.Noun} and switch?",
            $"Your {lost.Noun} belong{lost.S} to {owner}: switching drops {lost.It}. Cancel keeps {lost.It} and switches nothing. Nothing is sent to Azure DevOps.",
            $"{lost.Unsent}.",
            "Discard and switch",
            _ => Task.CompletedTask,
            "Switching…",
            $"The {lost.Noun} {lost.Is} dropped once the switch is saved.") with
        {
            IsDestructive = true,
            CancelText = lost.KeepText,
            StartsOnCancel = losesProfile,
        }) == ActionOutcome.Sent;
    }

    /// <summary>
    /// Uses another project and team of the current organisation, with the token and the stored lists as they are, and says
    /// so in a notice with Undo. With an unsent plan it asks first. When the plan or the team profile is lost, the notice
    /// says so and there is no Undo: neither would come back. A project the app works with already changes places with the
    /// current one, each with its own profile. False when nothing was changed.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="team">Its team.</param>
    /// <param name="keepProfile">Whether the team profile comes along: it is made for a project.</param>
    public Task<bool> SwitchAsync(ConnectOption project, ConnectOption team, bool keepProfile) => SwitchAsync(project, team, keepProfile, null);

    // before: how the project left stands among the others, when it goes back there (Undo).
    private async Task<bool> SwitchAsync(ConnectOption project, ConnectOption team, bool keepProfile, SavedProject? before)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(team);
        if (_connection.Primary is not { } current || (project.Id == current.ProjectId && team.Id == current.TeamId))
        {
            return false;
        }

        var lost = LostDrafts(current.Organization.BaseUri, project.Id, team.Id);
        var document = _connection.ProfileDocument;
        var listed = _connection.Listed(project.Id);
        var losesProfile = listed is null && !keepProfile && (document is not null || current.Profile != ConnectionProfile.None);
        if (!await MayDropAsync(lost, losesProfile) || !ReferenceEquals(current, _connection.Primary))
        {
            return false;
        }

        var comesAlong = keepProfile && listed is null;
        if (!await SaveAsync(current, project, team, comesAlong ? current.Profile : null, comesAlong ? document : null, before))
        {
            return false;
        }

        lost.Discard();
        var text = project.Id == current.ProjectId ? $"Now {team.Name}." : $"Now {project.Name}, {team.Name}.";
        if (lost.Any || losesProfile)
        {
            var gone = (lost.Any, losesProfile) switch
            {
                (true, true) => $"Your {lost.Noun} {lost.Was} dropped and the team profile was removed.",
                (true, false) => $"Your {lost.Noun} {lost.Was} dropped.",
                _ => "The team profile was removed.",
            };
            _actions.ReportSuccess($"{text} {gone}");
        }
        else
        {
            // After the save: a changed connection forgets the notice before it.
            var (oldProject, oldTeam) = (new ConnectOption(current.ProjectId, current.Project), new ConnectOption(current.TeamId, current.Team));
            _actions.ReportLocal(text, () => _ = SwitchAsync(oldProject, oldTeam, keepProfile: true, listed));
        }

        return true;
    }

    /// <summary>Whether <paramref name="profile"/> is for the current organisation (either URL form) and its token is saved: <see cref="ApplyAsync"/> takes it.</summary>
    public bool IsForCurrent(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return _connection.Primary is { } current
            && AdoOrganization.TryParse(profile.OrganizationUrl, out var organization, out _)
            && ConnectionService.IsSameOrganization(current.Organization, organization)
            && _connection.HasSavedToken(current.Organization);
    }

    /// <summary>
    /// Applies a profile for the current organisation: its sections are saved with the connection, the stored lists stay,
    /// and the project and team switch to the profile's when they differ. A project that is not found or cannot be read
    /// changes nothing, and the notice says why: the profile is made for it. A team profile there already is replaced only
    /// after a question, which offers its export. False when nothing was changed.
    /// </summary>
    public async Task<bool> ApplyAsync(Profile profile, string? text, string name)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (_connection.Primary is not { } current)
        {
            return false;
        }

        var (target, problem) = await FindAsync(current, profile);
        if (target is not var (project, team, note))
        {
            _actions.ReportFailure($"{name} was not applied, and nothing was changed. {problem}");
            return false;
        }

        // One of the others brings its own profile, which is then the one replaced; the current one stays with its project.
        var listed = _connection.Listed(project.Id);
        if (!ReferenceEquals(current, _connection.Primary) || !await MayReplaceAsync(name, project, team, listed))
        {
            return false;
        }

        var lost = LostDrafts(current.Organization.BaseUri, project.Id, team.Id);
        if (!await MayDropAsync(lost, losesProfile: listed is null ? _kept.Exists : HasProfile(listed)) || !ReferenceEquals(current, _connection.Primary)
            || !await SaveAsync(current, project, team, profile.ConnectionProfile, text))
        {
            return false;
        }

        lost.Discard();
        var switched = project.Id != current.ProjectId || team.Id != current.TeamId ? $" Now {project.Name}, {team.Name}." : string.Empty;
        _actions.ReportSuccess($"Applied {name}.{switched} {ConnectionProfileText.Summary(profile.ConnectionProfile)}{(note is null ? string.Empty : $" {note}")}");
        return true;
    }

    // The profile there is goes for good: asked first, with its export. True without one.
    private async Task<bool> MayReplaceAsync(string name, ConnectOption project, ConnectOption team, SavedProject? listed) =>
        (listed is null ? _kept.InWords : HasProfile(listed) ? $"the team profile of {listed.Project}" : null) is not { } there || await _actions.RunAsync(ActionRequest.ForLocalChoice(
            $"Replace {there}?",
            $"It is removed from this computer, and {name} takes its place. There is no Undo. Nothing is changed in Azure DevOps.",
            $"{project.Name} · {team.Name}",
            "Replace",
            _ => Task.CompletedTask,
            "Replacing…",
            "Replaced.") with
        {
            Name = "replace-profile",
            IsQuestion = true,
            IsDestructive = true,
            StartsOnCancel = true,
            Offer = new ActionOffer(KeptProfile.OfferText, () => _kept.ExportAsync(listed)),
        }) == ActionOutcome.Sent;

    private static bool HasProfile(SavedProject project) => project.ProfileDocument is not null || project.Profile != ConnectionProfile.None;

    private static bool IsOther(string? wanted, string current) =>
        wanted is not null && !string.Equals(wanted, current, StringComparison.OrdinalIgnoreCase);

    // The saved organisation and token: the same organisation keeps its stored lists.
    private async Task<bool> SaveAsync(ActiveConnection current, ConnectOption project, ConnectOption team, ConnectionProfile? profile, string? document, SavedProject? before = null)
    {
        // Read before the save, which ends it.
        var wasChecking = _connection.State == ConnectionState.Checking && _connection.Verification is { IsCompleted: false };
        try
        {
            await _connection.SaveAsync(
                current.Organization, null, project.Name, project.Id, team.Name, team.Id,
                _connection.SignedInAs ?? current.UserName, current.UserId, profile, document, before);
        }
        catch (SecretStoreException ex)
        {
            _actions.ReportFailure(ex.Message);
            return false;
        }

        if (wasChecking)
        {
            // Who the token belongs to was still being read, for the connection just replaced.
            _ = _connection.VerifyAsync();
        }

        return true;
    }

    // The project and team the profile names, read with the saved token when they are not the ones in use; or why there is
    // none to apply it to. A team that is not found is not the profile's subject: another is used, and the note says so.
    private static async Task<(Target? Found, string? Problem)> FindAsync(ActiveConnection current, Profile profile)
    {
        var project = new ConnectOption(current.ProjectId, current.Project);
        var team = new ConnectOption(current.TeamId, current.Team);
        var isOtherProject = IsOther(profile.Project, current.Project);
        if (!isOtherProject && !IsOther(profile.Team, current.Team))
        {
            return (new Target(project, team, null), null);
        }

        IReadOnlyList<ConnectOption> teams;
        try
        {
            if (isOtherProject)
            {
                if (Find(await ListProjectsAsync(current.Core), profile.Project) is not { } wanted)
                {
                    return (null, $"Its project, {profile.Project}, was not found in {current.Organization.Name}, or the token cannot see it.");
                }

                project = wanted;
            }

            teams = await ListTeamsAsync(current.Core, project.Id);
        }
        catch (AdoApiException ex)
        {
            return (null, $"Its project could not be read. {ConnectionErrors.Describe(ex)}");
        }

        if (Find(teams, profile.Team) is { } named)
        {
            return (new Target(project, named, null), null);
        }

        if (!isOtherProject)
        {
            return (new Target(project, team, $"Team {profile.Team} was not found, so {team.Name} was kept."), null);
        }

        return DefaultTeam(teams, project.Name, current.Team) is { } picked
            ? (new Target(project, picked, profile.Team is null ? null : $"Team {profile.Team} was not found, so {picked.Name} was picked."), null)
            : (null, $"{project.Name} has no team the token can see.");
    }

    // Where a profile is applied, and what the notice adds about it.
    private sealed record Target(ConnectOption Project, ConnectOption Team, string? Note);

    private static IReadOnlyList<ConnectOption> ByName(IEnumerable<ConnectOption> options) =>
        [.. options.OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase)];
}
