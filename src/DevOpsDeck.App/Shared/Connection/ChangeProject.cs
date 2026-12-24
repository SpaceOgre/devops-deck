using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>The "Change the project or team" dialog while it is open (<see cref="Current"/>); the window draws it.</summary>
public sealed partial class ChangeProjectPrompt(ConnectionService connection, ConnectionSwitcher switcher, KeptProfile profile) : ObservableObject
{
    /// <summary>The dialog shown, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial ChangeProjectViewModel? Current { get; private set; }

    public bool IsOpen => Current is not null;

    /// <summary>Opens the dialog for the current connection; true once another project or team is in use, false when it was closed.</summary>
    public async Task<bool> AskAsync()
    {
        if (IsOpen || connection.Primary is not { } current)
        {
            return false;
        }

        var dialog = new ChangeProjectViewModel(connection, current, switcher, profile);
        Current = dialog;
        try
        {
            return await dialog.Completed;
        }
        finally
        {
            Current = null;
        }
    }

    /// <summary>Closes the dialog without changing anything (another connection).</summary>
    public void Close() => Current?.Cancel();
}

/// <summary>
/// Changes the project, its team and what happens to its team profile, together: nothing is in use before
/// <see cref="ApplyCommand"/>. The profile stays when only the team changes. It was made for its project, so with another
/// project it is removed unless the user keeps it, and can be exported first. Local settings only: nothing is changed in
/// Azure DevOps.
/// </summary>
public sealed partial class ChangeProjectViewModel : ObservableObject
{
    private readonly ConnectionService _connection;
    private readonly ActiveConnection _current;
    private readonly ConnectionSwitcher _switcher;
    private readonly KeptProfile _profile;
    private readonly TaskCompletionSource<bool> _completed = new();
    private readonly Task _readingProjects;
    private Task _readingTeams;
    private bool _filling;
    private bool _saving;
    private int _teamReads;

    public ChangeProjectViewModel(
        ConnectionService connection, ActiveConnection current, ConnectionSwitcher switcher, KeptProfile profile)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _switcher = switcher ?? throw new ArgumentNullException(nameof(switcher));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        HasProfile = profile.Exists;
        var project = new ConnectOption(current.ProjectId, current.Project);
        Fill(Projects, [project], project, o => SelectedProject = o);
        _readingProjects = ReadProjectsAsync(project);
        _readingTeams = ReadTeamsAsync(project);
    }

    public SearchPickerItems<ConnectOption> Projects { get; } = new(o => o.Name);

    /// <summary>The teams of <see cref="SelectedProject"/>.</summary>
    public SearchPickerItems<ConnectOption> Teams { get; } = new(o => o.Name);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnotherProject), nameof(AsksAboutProfile))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial ConnectOption? SelectedProject { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial ConnectOption? SelectedTeam { get; set; }

    // Why the projects could not be read, or null.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Error))]
    private partial string? ProjectsError { get; set; }

    // Why the project's teams could not be read, or that it has none; null otherwise.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Error))]
    private partial string? TeamsError { get; set; }

    /// <summary>What went wrong; nothing was changed.</summary>
    public string? Error => TeamsError ?? ProjectsError;

    /// <summary>The project's teams are being read.</summary>
    [ObservableProperty]
    public partial bool IsReading { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsSaving { get; private set; }

    public bool HasProfile { get; }

    public bool IsAnotherProject => SelectedProject is { } project && project.Id != _current.ProjectId;

    /// <summary>
    /// Only another project asks about the profile: it is made for a project, not for a team. One the app works with already
    /// has its own, and the current one's stays with its project.
    /// </summary>
    public bool AsksAboutProfile => HasProfile && IsAnotherProject && _connection.Listed(SelectedProject!.Id) is null;

    public string ProfileQuestion => $"Keep the team profile? It is used with {_current.Project}.";

    /// <summary>Whether the profile comes along to another project; off until chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemovesProfile), nameof(ProfileNote))]
    public partial bool KeepsProfile { get; private set; }

    public bool RemovesProfile => !KeepsProfile;

    /// <summary>What the choice about the profile means.</summary>
    public string ProfileNote => KeepsProfile
        ? "Its pipelines, repositories and environments stay as they are. Change them in Settings › Team profile."
        : $"{WordText.Capital(_profile.InWords ?? "the team profile")} is removed from this computer"
            + (_profile.HasUnapplied ? ", and so are your changes to it that are not applied" : string.Empty)
            + ". There is no Undo.";

    internal Task<bool> Completed => _completed.Task;

    /// <summary>Completes once the lists are read (tests, screenshots).</summary>
    public async Task WhenIdleAsync()
    {
        await _readingProjects;
        await _readingTeams;
    }

    [RelayCommand]
    public void KeepProfile() => KeepsProfile = true;

    [RelayCommand]
    public void RemoveProfile() => KeepsProfile = false;

    [RelayCommand]
    private async Task ExportAsync() => await _profile.ExportAsync();

    /// <summary>Uses the project and team. A plan that would be lost is asked about first; when it is kept, the dialog stays open.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (SelectedProject is not { } project || SelectedTeam is not { } team)
        {
            return;
        }

        // From here the window closes the dialog when the connection changes, which must not count as Cancel.
        _saving = IsSaving = true;
        bool changed;
        try
        {
            changed = await _switcher.SwitchAsync(project, team, keepProfile: !IsAnotherProject || KeepsProfile);
        }
        finally
        {
            _saving = IsSaving = false;
        }

        if (changed || !ReferenceEquals(_current, _connection.Primary))
        {
            _completed.TrySetResult(changed);
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        if (!_saving)
        {
            _teamReads++;
            _completed.TrySetResult(false);
        }
    }

    partial void OnSelectedProjectChanged(ConnectOption? value)
    {
        if (_filling)
        {
            return;
        }

        SelectedTeam = null;
        Teams.All.Clear();
        if (value is not null)
        {
            _readingTeams = ReadTeamsAsync(value);
            return;
        }

        // Nothing picked: an answer on its way is of no project.
        _teamReads++;
        (IsReading, TeamsError) = (false, null);
    }

    private bool CanApply() =>
        !IsSaving && SelectedProject is { } project && SelectedTeam is { } team
        && (project.Id != _current.ProjectId || team.Id != _current.TeamId);

    private async Task ReadProjectsAsync(ConnectOption used)
    {
        try
        {
            var projects = await ConnectionSwitcher.ListProjectsAsync(_current.Core);
            if (!_completed.Task.IsCompleted)
            {
                // What was picked meanwhile stays picked; the one in use is offered also when the token does not list it.
                Fill(Projects, projects.Any(p => p.Id == used.Id) ? projects : [used, .. projects], SelectedProject, o => SelectedProject = o);
            }
        }
        catch (AdoApiException ex)
        {
            ProjectsError = $"Could not read the projects. {ConnectionErrors.Describe(ex)}";
        }
    }

    private async Task ReadTeamsAsync(ConnectOption project)
    {
        var read = ++_teamReads;
        TeamsError = null;
        IsReading = true;
        var isUsed = project.Id == _current.ProjectId;
        var usedTeam = new ConnectOption(_current.TeamId, _current.Team);
        if (isUsed)
        {
            Fill(Teams, [usedTeam], usedTeam, o => SelectedTeam = o);
        }

        try
        {
            var teams = await ConnectionSwitcher.ListTeamsAsync(_current.Core, project.Id);
            if (read != _teamReads)
            {
                return;
            }

            if (isUsed)
            {
                Fill(Teams, teams.Any(t => t.Id == usedTeam.Id) ? teams : [usedTeam, .. teams], SelectedTeam, o => SelectedTeam = o);
                return;
            }

            Fill(Teams, teams, ConnectionSwitcher.DefaultTeam(teams, project.Name, _current.Team), o => SelectedTeam = o);
            TeamsError = teams.Count == 0 ? $"{project.Name} has no team the token can see. Pick another project." : null;
        }
        catch (AdoApiException ex) when (read == _teamReads)
        {
            TeamsError = $"Could not read the teams of {project.Name}. {ConnectionErrors.Describe(ex)}";
        }
        catch (AdoApiException)
        {
            // Another project was picked, or the dialog closed: the answer no longer matters.
        }
        finally
        {
            if (read == _teamReads)
            {
                IsReading = false;
            }
        }
    }

    // A picker whose items are replaced writes null back to its selection: the pick is set again once they are in.
    private void Fill(SearchPickerItems<ConnectOption> items, IReadOnlyList<ConnectOption> options, ConnectOption? picked, Action<ConnectOption?> select)
    {
        _filling = true;
        try
        {
            items.All.Clear();
            foreach (var option in options)
            {
                items.All.Add(option);
            }

            select(picked is null ? null : options.FirstOrDefault(o => o.Id == picked.Id) ?? picked);
        }
        finally
        {
            _filling = false;
        }
    }
}
