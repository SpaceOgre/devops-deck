using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Connect;

/// <summary>The steps of Connect, shown one at a time.</summary>
public enum ConnectStep
{
    /// <summary>An address, any link of the organisation, or a profile file.</summary>
    Organisation = 1,

    /// <summary>How to sign in, checked before the next step.</summary>
    Token,

    /// <summary>Who is signed in, what will be missing, and the project and team.</summary>
    Project,
}

/// <summary>
/// The Connect page, for the first connection and for Settings' Switch…: three steps, one at a time. Nothing is saved
/// before the last button, so with Switch… the connection there is, its token and its stored lists stay until then, and
/// leaving earlier changes nothing. The project, team and token of the connection there is are changed in Settings ›
/// Connection, not here. The token is in its field only: never in a message, a log or the settings file. The other way to sign
/// in, the Azure CLI, is <see cref="ConnectSignIn"/>'s.
/// </summary>
public sealed partial class ConnectViewModel : ObservableObject, IActionPage, ILoadingPage, IPageLifecycle, IDisposable
{
    /// <summary><c>--action</c> name: start again at the first step.</summary>
    public const string AnotherOrganizationAction = "another-organisation";

    /// <summary><c>--action</c> name: press Next or Check it, whichever step is shown.</summary>
    public const string ConnectAction = "connect";

    /// <summary>The start of the <c>--action</c> that types an address or link in the first step.</summary>
    public const string AddressAction = "connect:address:";

    /// <summary>The start of the <c>--action</c> that goes to step 2 or 3 with invented answers; fixture mode only.</summary>
    public const string StepAction = "connect:step:";

    /// <summary>The invented organisation that <see cref="StepAction"/> connects to when no address is typed.</summary>
    public const string SampleAddress = "https://dev.azure.com/fabrikam-other";

    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private readonly ConnectionSwitcher _switcher;
    private readonly ActiveConnection? _current;
    private readonly SavedConnection? _withoutToken;
    private AdoHttp? _checked;
    private Guid? _userId;
    private CancellationTokenSource? _tokenCheck;
    private CancellationTokenSource? _projectLoad;
    private Task _loading = Task.CompletedTask;
    private (string? Project, string? Team) _wanted;
    private bool _isSaved;

    public ConnectViewModel(AppServices services, INavigator navigator, ConnectionSwitcher? switcher = null)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        _switcher = switcher ?? services.Switcher;
        _current = Connection.Primary;
        _withoutToken = Connection.WithoutToken;
        Guide = new TokenGuide(() => Organization, services.Actions, services.Launcher.OpenAsync);
        SignIn = new ConnectSignIn(Connection, services.Actions, services.Launcher.OpenAsync, () => CheckTokenCommand.ExecuteAsync(null), DropCheck);
        StartOver();
        Notice = _current is null ? Connection.Error : null;
    }

    private ConnectionService Connection => _services.Connection;

    private KeptProfile Kept => _services.KeptProfile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOrganisationStep), nameof(IsTokenStep), nameof(IsProjectStep), nameof(StepText), nameof(StepTitle))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(PreviousCommand), nameof(CheckTokenCommand), nameof(SaveCommand))]
    public partial ConnectStep Step { get; private set; } = ConnectStep.Organisation;

    public bool IsOrganisationStep => Step == ConnectStep.Organisation;

    public bool IsTokenStep => Step == ConnectStep.Token;

    public bool IsProjectStep => Step == ConnectStep.Project;

    public string StepText => $"Step {(int)Step} of 3";

    public string StepTitle => Step switch
    {
        ConnectStep.Organisation => "Your organisation",
        ConnectStep.Token => "How to sign in",
        ConnectStep.Project => "Project and team",
    };

    public string PageTitle => HasConnection ? "Switch organisation" : "Connect to Azure DevOps";

    /// <summary>Whether there is a connection, which stays until the last step is done.</summary>
    public bool HasConnection => _current is not null;

    /// <summary>What is wrong in the step shown, in a sentence or two.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>What to know before going on: the stored token is gone, or what a profile file filled in.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    // --- Step 1: the organisation

    /// <summary>The address or link as typed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial string Address { get; set; } = string.Empty;

    /// <summary>The organisation read from <see cref="Address"/> by Next; the token goes only there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TokenFor), nameof(ReplaceNotice), nameof(OffersExport), nameof(SaveLabel))]
    public partial AdoOrganization? Organization { get; private set; }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    public void Next()
    {
        Error = null;
        if (!AdoOrganization.TryParse(Address, out var organization, out var problem))
        {
            Error = problem;
            return;
        }

        if (_current is { } current && ConnectionService.IsSameOrganization(current.Organization, organization))
        {
            Error = $"You are connected to {current.Organization.Name} already. Its project, team and sign-in are changed in Settings › Connection.";
            return;
        }

        GoToToken(organization);
    }

    private bool CanGoNext() => IsOrganisationStep && !string.IsNullOrWhiteSpace(Address);

    private void GoToToken(AdoOrganization organization)
    {
        Notice = null;
        if (_import is { } import && !ConnectionService.IsSameOrganization(import.Organization, organization))
        {
            Notice = $"{import.Name} is for {import.Organization.Name}, so it is not used.";
            _import = null;
        }

        if (Organization is not { } before || !ConnectionService.IsSameOrganization(before, organization))
        {
            // A token pasted for one organisation is never sent to another.
            Token = string.Empty;
            ForgetSignIn();
        }

        Organization = organization;
        SignIn.Cli.Organization = organization.Name;
        _wanted = _import is { } file ? (file.Profile.Project, file.Profile.Team)
            : IsAgain ? (_withoutToken!.Project, _withoutToken.Team)
            : (null, null);
        Step = ConnectStep.Token;
    }

    // The saved connection whose token is gone is connected again, not another one.
    private bool IsAgain => _withoutToken is { } saved && Organization is { } organization
        && AdoOrganization.TryParse(saved.OrganizationUrl, out var its, out _) && ConnectionService.IsSameOrganization(its, organization);

    // --- Step 2: how to sign in

    /// <summary>The two ways, and the check of the one chosen.</summary>
    public ConnectSignIn SignIn { get; }

    /// <summary>What to tick, and the link to the page where a token is made.</summary>
    public TokenGuide Guide { get; }

    /// <summary>Which organisation the token is for, and where it is kept.</summary>
    public string TokenFor => $"{TokenGuide.KeptIn(Connection.SecretStoreDescription)} It is for {Organization?.Name}.";

    /// <summary>The personal access token as typed (masked in the view). Emptied once saved, and when the page is left.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckTokenCommand))]
    public partial string Token { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckTokenCommand))]
    public partial bool IsCheckingToken { get; private set; }

    /// <summary>Asks Azure DevOps whose sign-in it is and which projects it can see; only then the last step shows.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckToken))]
    public async Task CheckTokenAsync()
    {
        if (Organization is not { } organization)
        {
            return;
        }

        Error = null;
        Token = SignIn.IsAzureCli ? string.Empty : Token;
        ForgetSignIn(keepsProblem: true);
        var stop = Restart(ref _tokenCheck);
        IsCheckingToken = true;
        try
        {
            switch (await SignIn.CheckAsync(organization, Token.Trim(), stop))
            {
                case ConnectSignedIn(var http, var me, var projects):
                    (_checked, _userId) = (http, me.Id);
                    SignedInAs = me.DisplayName ?? me.UniqueName ?? "you";
                    foreach (var project in projects)
                    {
                        ProjectChoices.All.Add(project);
                    }

                    Notice = null;
                    SignIn.Cli.StopWaiting();
                    Step = ConnectStep.Project;
                    PickProject(projects);
                    break;
                case ConnectRefused(var text, var isAddress):
                    Error = text;
                    Step = isAddress ? ConnectStep.Organisation : Step;
                    break;
                default:
                    throw new System.Diagnostics.UnreachableException();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Back was pressed, or the page was left.
        }
        finally
        {
            if (stop == _tokenCheck?.Token)
            {
                IsCheckingToken = false;
            }
        }
    }

    private bool CanCheckToken() => IsTokenStep && !IsCheckingToken && (SignIn.IsAzureCli || !string.IsNullOrWhiteSpace(Token));

    // What is saved is what was checked: a token changed meanwhile drops the check of the one before.
    partial void OnTokenChanged(string value) => DropCheck();

    private void DropCheck()
    {
        Error = null;
        Stop(ref _tokenCheck);
        IsCheckingToken = false;
        CheckTokenCommand.NotifyCanExecuteChanged();
    }

    partial void OnAddressChanged(string value) => Error = null;

    // --- Step 3: the project and team

    /// <summary>Who is signed in, once checked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WithAzureCli))]
    public partial string? SignedInAs { get; private set; }

    /// <summary>After the name: that it is the Azure CLI's sign-in; empty with a token.</summary>
    public string WithAzureCli => SignIn.IsAzureCli ? "with the Azure CLI" : string.Empty;

    /// <summary>The project picker's items and what is typed in it.</summary>
    public SearchPickerItems<ConnectOption> ProjectChoices { get; } = new(o => o.Name);

    /// <summary>The team picker's items and what is typed in it.</summary>
    public SearchPickerItems<ConnectOption> TeamChoices { get; } = new(o => o.Name);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ReplaceNotice), nameof(OffersExport), nameof(ImportNotice))]
    public partial ConnectOption? SelectedProject { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial ConnectOption? SelectedTeam { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingTeams { get; private set; }

    /// <summary>What the token will not give in the project picked.</summary>
    public ConnectAccess Access { get; } = new();

    /// <summary>
    /// What the last button removes: with Switch… the connection there is, its team profile included; when a connection
    /// whose token was gone is made again for another project, its profile, which is made for one. Null: nothing.
    /// </summary>
    public string? ReplaceNotice
    {
        get
        {
            var unapplied = Kept.UnappliedInWords is { } changes ? $"{changes}, " : string.Empty;
            if (_current is { } current)
            {
                return $"{current.Organization.Name} is then removed from this computer: {(current.Http.SignIn.HasScopes ? "its token, " : string.Empty)}{Profile(", ")}{unapplied}the stored lists, which pipeline runs you hid and which wiki you chose.";
            }

            if (_withoutToken is not { } saved || Organization is null)
            {
                return null;
            }

            if (!IsAgain)
            {
                return $"What is stored of the connection before is then removed from this computer: {Profile(", ")}the lists, which pipeline runs you hid and which wiki you chose.";
            }

            var gone = new List<string>();
            if (LosesOwnProfile)
            {
                gone.Add(UsedImport is { } import
                    ? $"{WordText.Capital(Kept.InWords!)} is then replaced by {import.Name}."
                    : $"{WordText.Capital(Kept.InWords!)} is made for {saved.Project}, so it is then removed.");
            }

            if (IsOtherPerson)
            {
                gone.Add($"This is not {saved.SignedInAs ?? "the same person"}'s {(SignIn.IsAzureCli ? "sign-in" : "token")}: the stored lists are then removed and read again, and pipeline runs you hid show again.");
            }

            return gone.Count == 0 ? null : string.Join(' ', gone);

            string Profile(string after) => Kept.AllInWords is { } profile ? profile + after : string.Empty;
        }
    }

    /// <summary>Whether a team profile is removed, which can be exported first.</summary>
    public bool OffersExport => LosesProfile && Kept.AllInWords is not null;

    private bool LosesProfile => HasConnection || (_withoutToken is not null && Organization is not null && (!IsAgain || LosesOwnProfile));

    // A profile is made for its project, and a file takes its place.
    private bool LosesOwnProfile => IsAgain && Kept.Exists
        && (UsedImport is not null || (SelectedProject is { } project && project.Id != _withoutToken!.ProjectId));

    // The stored lists are the first person's.
    private bool IsOtherPerson => IsAgain && (_withoutToken!.UserId is { } before && _userId is { } now
        ? before != now
        : _withoutToken.SignedInAs is { } name && SignedInAs is { } signedIn && !string.Equals(name, signedIn, StringComparison.OrdinalIgnoreCase));

    public string SaveLabel => HasConnection ? $"Switch to {Organization?.Name}" : "Open DevOpsDeck";

    [RelayCommand]
    private Task<bool> ExportProfileAsync() => !HasConnection && LosesOwnProfile ? Kept.ExportAsync() : Kept.ExportAllAsync();

    // The one wanted by a profile file or a connection before, else the only one there is: never just the first of many.
    private void PickProject(IReadOnlyList<ConnectOption> projects)
    {
        if (ConnectionSwitcher.Find(projects, _wanted.Project) is { } found)
        {
            SelectedProject = found;
            return;
        }

        if (_wanted.Project is { } missing)
        {
            Notice = $"The project {missing} was not found, or {SignIn.Kind.Who} cannot see it. Pick the one to use.";
        }
        else if (projects.Count == 1)
        {
            SelectedProject = projects[0];
        }
    }

    partial void OnSelectedProjectChanged(ConnectOption? value)
    {
        TeamChoices.All.Clear();
        SelectedTeam = null;
        Access.Clear();
        var stop = Restart(ref _projectLoad);
        if (value is not null && _checked is { } http)
        {
            Error = null;
            _loading = LoadProjectAsync(http, value, stop);
        }
    }

    // The project's teams, and then what the token gives in it: neither keeps the page from being used meanwhile.
    private async Task LoadProjectAsync(AdoHttp http, ConnectOption project, CancellationToken stop)
    {
        IsLoadingTeams = true;
        try
        {
            var teams = await ConnectionSwitcher.ListTeamsAsync(new CoreClient(http), project.Id, stop);
            if (stop.IsCancellationRequested)
            {
                return;
            }

            foreach (var team in teams)
            {
                TeamChoices.All.Add(team);
            }

            SelectedTeam = ConnectionSwitcher.DefaultTeam(teams, project.Name, _wanted.Team);
            Error = teams.Count == 0 ? $"{project.Name} has no teams {SignIn.Kind.Who} can see. Pick another project." : null;
            var isWanted = string.Equals(project.Name, _wanted.Project, StringComparison.OrdinalIgnoreCase);
            Notice = isWanted && _wanted.Team is { } wanted && SelectedTeam is { } picked && ConnectionSwitcher.Find(teams, wanted) is null
                ? $"The team {wanted} was not found, so {picked.Name} is picked."
                : null;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return;
        }
        catch (AdoApiException ex)
        {
            if (!stop.IsCancellationRequested)
            {
                Error = $"The teams of {project.Name} could not be read. {ConnectionErrors.Describe(ex)}";
            }
        }
        finally
        {
            if (!stop.IsCancellationRequested)
            {
                IsLoadingTeams = false;
            }
        }

        // Only a token has scopes to look at.
        if (!stop.IsCancellationRequested && SelectedTeam is { } forTeam && http.SignIn.HasScopes)
        {
            await Access.CheckAsync(
                Connection.TokenAccess, new ActiveConnection(http, project.Name, project.Id, forTeam.Name, forTeam.Id), stop);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    public async Task SaveAsync()
    {
        if (_checked is null || Organization is not { } organization || SelectedProject is not { } project || SelectedTeam is not { } team)
        {
            return;
        }

        var lost = _switcher.LostDrafts(organization.BaseUri, project.Id, team.Id, IsOtherPerson);
        if (!await _switcher.MayDropAsync(lost, losesProfile: LosesProfile && Kept.IsAtStake, IsOtherPerson))
        {
            return;
        }

        // Saving replaces the connection, which drops this page: what comes after the save reads nothing of it.
        var (import, seen, isOtherPerson) = (UsedImport, Access.Result, IsOtherPerson);
        var (profile, document) = import is not null ? (import.Profile.ConnectionProfile, import.Text)
            : IsAgain && !LosesOwnProfile ? (_withoutToken!.Profile, _withoutToken.ProfileDocument)
            : (null, null);
        string? left;
        _isSaved = true;
        var cli = SignIn.Take();
        try
        {
            left = await Connection.SaveAsync(
                organization, Token, project.Name, project.Id, team.Name, team.Id, SignedInAs, _userId, profile, document, azureCli: cli);
        }
        catch (Exception ex) when (ex is SecretStoreException or IOException or UnauthorizedAccessException)
        {
            _isSaved = false;
            SignIn.GiveBack(cli);
            Error = ex is SecretStoreException ? ex.Message : $"The connection could not be saved: {ex.Message}";
            return;
        }

        Token = string.Empty;

        // Only now: a save that failed leaves the plan as it was.
        lost.Discard();

        if (isOtherPerson && !await ClearListsAsync())
        {
            left = "You are connected, but the lists of the person before could not be removed. Settings › Connection › Clear stored lists tries again.";
        }

        if (seen is not null)
        {
            Connection.TokenAccess.Keep(seen);
        }
        else
        {
            Connection.TokenAccess.StartCheck();
        }

        if (left is not null)
        {
            _services.Actions.ReportFailure(left);
        }
        else if (import is not null)
        {
            _services.Actions.ReportSuccess($"Applied {import.Name}. {Shared.Profiles.ConnectionProfileText.Summary(import.Profile.ConnectionProfile)}");
        }

        _navigator.NavigateTo(MainWindowViewModel.HomePage);
    }

    private async Task<bool> ClearListsAsync()
    {
        try
        {
            await Connection.ClearCachedDataAsync(_services.Avatars.ClearAsync);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private bool CanSave() => IsProjectStep && _checked is not null && SelectedProject is not null && SelectedTeam is not null;

    // --- Between the steps

    /// <summary>The step before, with what was typed.</summary>
    [RelayCommand(CanExecute = nameof(CanGoBack))]
    public void Previous()
    {
        Stop(ref _tokenCheck);
        Stop(ref _projectLoad);
        SignIn.Cli.StopWaiting();
        (IsCheckingToken, IsLoadingTeams) = (false, false);
        (Error, Notice) = (null, null);
        Step = Step == ConnectStep.Project ? ConnectStep.Token : ConnectStep.Organisation;
    }

    private bool CanGoBack() => !IsOrganisationStep;

    /// <summary>Back to Settings, where Switch… was pressed: nothing is changed.</summary>
    [RelayCommand]
    public void Cancel() => _navigator.NavigateTo(MainWindowViewModel.SettingsPage);

    /// <summary>
    /// Forgets everything typed, the token first, and starts at the first step; at the second for a connection whose token
    /// is gone, which only needs a new one.
    /// </summary>
    public void StartOver()
    {
        Stop(ref _tokenCheck);
        SignIn.Cli.StopWaiting();
        SignIn.UseToken();
        Token = string.Empty;
        Address = string.Empty;
        ForgetSignIn();
        (_import, _wanted, Organization, IsCheckingToken) = (null, (null, null), null, false);
        (Error, Notice) = (null, null);
        Step = ConnectStep.Organisation;
        if (_withoutToken is { } saved && AdoOrganization.TryParse(saved.OrganizationUrl, out var organization, out _))
        {
            Address = organization.BaseUri.AbsoluteUri.TrimEnd('/');
            GoToToken(organization);
        }
    }

    public void OnShown()
    {
        // Settings › Team profile may have changes since it was shown last.
        OnPropertyChanged(nameof(ReplaceNotice));
        OnPropertyChanged(nameof(OffersExport));
        if (_switcher.TakeStart()?.ProfilePath is { } path)
        {
            _loading = UseProfileAsync(path);
        }
    }

    /// <summary>
    /// Left before the last button: the token is forgotten. While connected the switch is off and nothing of it is kept; on
    /// the first start the address stays. A profile file that was not applied is said.
    /// </summary>
    public void OnHidden()
    {
        if (_isSaved)
        {
            return;
        }

        if (_import is { } import)
        {
            _services.Actions.ReportFailure($"{import.Name} is not applied: Connect was left before the last step.");
        }

        if (HasConnection)
        {
            StartOver();
            return;
        }

        Token = string.Empty;
        SignIn.Cli.StopWaiting();
        ForgetSignIn();
        if (IsProjectStep)
        {
            Previous();
        }
    }

    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Is(AnotherOrganizationAction))
        {
            StartOver();
            return true;
        }

        if (Is(ImportProfileAction))
        {
            _ = PickProfileAsync();
            return true;
        }

        if (name.StartsWith(AddressAction, StringComparison.OrdinalIgnoreCase) && IsOrganisationStep)
        {
            Address = name[AddressAction.Length..];
            return true;
        }

        if (name.StartsWith(StepAction, StringComparison.OrdinalIgnoreCase))
        {
            return _services.IsFixtureMode && int.TryParse(name[StepAction.Length..], out var step) && GoToStep(step);
        }

        return (IsTokenStep && SignIn.StartAction(name)) || (Is(ConnectAction) && PressNext());

        bool Is(string action) => string.Equals(name, action, StringComparison.OrdinalIgnoreCase);
    }

    private bool PressNext()
    {
        if (NextCommand.CanExecute(null))
        {
            Next();
            return true;
        }

        if (!CheckTokenCommand.CanExecute(null))
        {
            return false;
        }

        _ = CheckTokenCommand.ExecuteAsync(null);
        return true;
    }

    // Pictures and tests: with an invented organisation and the fixtures' dummy token, never typed over a real one.
    private bool GoToStep(int step)
    {
        if (IsOrganisationStep && step >= 2)
        {
            Address = string.IsNullOrWhiteSpace(Address) ? SampleAddress : Address;
            Next();
        }

        if (IsTokenStep && step == 3)
        {
            Token = SignIn.IsAzureCli ? string.Empty : FixtureMode.Token;
            _ = CheckTokenCommand.ExecuteAsync(null);
        }

        return true;
    }

    /// <summary>Completes once what was started has ended: the token's check, the teams and what the token gives (tests, screenshots).</summary>
    public async Task WhenLoadedAsync()
    {
        await (CheckTokenCommand.ExecutionTask ?? Task.CompletedTask);
        for (var seen = Task.CompletedTask; !ReferenceEquals(seen, _loading);)
        {
            seen = _loading;
            await seen;
        }
    }

    public void Dispose()
    {
        Stop(ref _tokenCheck);
        Stop(ref _projectLoad);
        SignIn.Dispose();
    }

    // What was picked is picked again after the next check.
    private void ForgetSignIn(bool keepsProblem = false)
    {
        Stop(ref _projectLoad);
        if (SelectedProject is { } picked)
        {
            _wanted = (picked.Name, SelectedTeam?.Name);
        }

        (keepsProblem ? (Action)SignIn.DropHeld : SignIn.Forget)();
        (_checked, _userId, SignedInAs) = (null, null, null);
        SelectedProject = null;
        ProjectChoices.All.Clear();
        ProjectChoices.Query = string.Empty;
        TeamChoices.Query = string.Empty;
        IsLoadingTeams = false;
    }

    private static CancellationToken Restart(ref CancellationTokenSource? running)
    {
        Stop(ref running);
        running = new CancellationTokenSource();
        return running.Token;
    }

    private static void Stop(ref CancellationTokenSource? running)
    {
        running?.Cancel();
        running?.Dispose();
        running = null;
    }
}
