using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Settings › Connection: the organisation (Switch opens Connect), the projects with their teams and team profiles
/// (<see cref="ProjectsCard"/>), the token (<see cref="TokenTabViewModel"/>, Replace), what is stored, and leaving. Project and
/// team are settings of this computer: nothing is changed in Azure DevOps.
/// </summary>
public sealed partial class ConnectionSettingsViewModel : ObservableObject, IDisposable
{
    /// <summary>The <c>--action</c> that opens "Replace the token".</summary>
    public const string ReplaceTokenActionName = "token:replace";

    /// <summary>The <c>--action</c> that opens the dialog from a token to the Azure CLI, or back.</summary>
    public const string ChangeSignInActionName = "sign-in:change";

    /// <summary>The <c>--action</c> that opens "Change the project or team".</summary>
    public const string ChangeProjectActionName = "project:change";

    /// <summary>The <c>--action</c> that opens "Add a project".</summary>
    public const string AddProjectActionName = "project:add";

    /// <summary>The <c>--action</c> of Switch: Connect, for another organisation.</summary>
    public const string SwitchActionName = "switch-organisation";

    private readonly AppServices _services;
    private readonly INavigator _navigator;

    /// <param name="services">The app's services.</param>
    /// <param name="navigator">Opens Connect and Help.</param>
    public ConnectionSettingsViewModel(AppServices services, INavigator navigator)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        Token = new TokenTabViewModel(services);
        Projects = new ProjectsCard(services);
        services.Connection.PropertyChanged += OnConnectionChanged;
        services.Connection.ProjectsChanged += OnProjectsChanged;
    }

    /// <summary>What the token can do.</summary>
    public TokenTabViewModel Token { get; }

    /// <summary>The projects the app works with, each with its team and team profile.</summary>
    public ProjectsCard Projects { get; }

    /// <summary>What Disconnect removes, in one line.</summary>
    public string DisconnectNote
    {
        get
        {
            string[] gone =
            [
                .. HasToken ? ["the token"] : Array.Empty<string>(),
                .. _services.KeptProfile.AllInWords is { } profiles ? [_services.Connection.Projects.Count > 1 ? profiles : "the team profile"] : Array.Empty<string>(),
                "all that was read",
            ];
            return $"Removes {WordText.Join(gone)} from this computer";
        }
    }

    public bool IsConnected => _services.Connection.Primary is not null;

    public string Organization => _services.Connection.Primary?.Organization.BaseUri.AbsoluteUri.TrimEnd('/') ?? string.Empty;

    /// <summary>Whether the person signed in with an access token, which has scopes and can be replaced.</summary>
    public bool HasToken => IsConnected && _services.Connection.CliSignIn is null;

    /// <summary>Whether they did with the Azure CLI, which gives the app all they may do.</summary>
    public bool HasAzureCli => _services.Connection.CliSignIn is not null;

    /// <summary>How, and as whom.</summary>
    public string SignedInAs => (HasAzureCli ? "Azure CLI" : "Access token") + (_services.Connection.SignedInAs is { } name ? $", as {name}" : string.Empty);

    /// <summary>What is wrong with the Azure CLI's sign-in, or how and as whom.</summary>
    public string SignInNote => HasAzureCli && TokenProblem is { } problem ? problem : SignedInAs;

    public bool HasSignInProblem => HasAzureCli && HasTokenProblem;

    /// <summary>Where the token is kept, or why it does not work.</summary>
    public string TokenNote => TokenProblem ?? $"The token is kept in {_services.Connection.SecretStoreDescription}";

    public bool HasTokenProblem => TokenProblem is not null;

    private string? TokenProblem => _services.Connection.State == ConnectionState.Failed ? _services.Connection.Error : null;

    /// <summary>Completes once a check of the token has ended (screenshots, tests).</summary>
    public Task WhenIdleAsync() => Token.WhenIdleAsync();

    /// <summary>Opens Connect for another organisation. The current connection stays until that one is saved.</summary>
    [RelayCommand]
    public void SwitchOrganization()
    {
        if (IsConnected)
        {
            _services.Switcher.Start = new ConnectStart();
        }

        _navigator.NavigateTo(MainWindowViewModel.ConnectPage);
    }

    /// <summary>Opens the dialog that changes the project, its team and what happens to its team profile.</summary>
    [RelayCommand(CanExecute = nameof(IsConnected))]
    public Task ChangeProjectAsync() => _services.ChangeProject.AskAsync();

    /// <summary>Opens the dialog; what the new token can do is checked by itself once it is in use.</summary>
    [RelayCommand(CanExecute = nameof(IsConnected))]
    public Task ReplaceTokenAsync() => _services.ReplaceToken.AskAsync();

    /// <summary>Opens the dialog from the way there is to the other one.</summary>
    [RelayCommand(CanExecute = nameof(IsConnected))]
    public Task ChangeSignInAsync() => _services.ReplaceToken.AskAsync(HasAzureCli ? SignInChange.ToToken : SignInChange.ToAzureCli);

    /// <summary>
    /// Asks through the action pipeline (a danger button; the dialog names what goes), disconnects on confirm and then
    /// opens Connect. Cancelled, nothing changes.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsConnected))]
    public async Task DisconnectAsync()
    {
        if (_services.Connection.Primary is not { } current || !Disconnect.Check(_services.Connection).CanRun)
        {
            return;
        }

        var unsent = UnsentDrafts.Of(_services.Drafts);
        var outcome = await _services.Actions.RunAsync(Disconnect.Create(_services.Connection, current, unsent, _services.Claude.Files, _services.KeptProfile, _services.CommentDrafts.For(current.CacheKey), _services.WikiDrafts.For(current.CacheKey)));

        // Also when something could not be deleted (the notice says what): the connection is gone all the same.
        if (outcome == ActionOutcome.Sent || (outcome == ActionOutcome.Failed && _services.Connection.Primary is null))
        {
            foreach (var draft in _services.Drafts)
            {
                draft.Discard();
            }

            _navigator.NavigateTo(MainWindowViewModel.ConnectPage);
        }
    }

    /// <summary>
    /// Asks through the action pipeline (the dialog names what goes and what stays), then deletes the connection's
    /// stored lists and reads them again (<see cref="ClearCache"/>). Cancelled, nothing changes.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsConnected))]
    public async Task ClearCacheAsync()
    {
        if (_services.Connection.Primary is { } current && ClearCache.Check(_services.Connection).CanRun)
        {
            await _services.Actions.RunAsync(ClearCache.Create(_services.Connection, current, _services.Avatars, _services.Claude.Files));
        }
    }

    [RelayCommand]
    public void OpenHelp(string topic) => HelpFeature.Show(_navigator, topic);

    /// <summary>The page is left: a check started here stops.</summary>
    public void OnHidden() => Token.StopChecking();

    public void Dispose()
    {
        _services.Connection.PropertyChanged -= OnConnectionChanged;
        _services.Connection.ProjectsChanged -= OnProjectsChanged;
        Token.Dispose();
        Projects.Dispose();
    }

    private void OnProjectsChanged(object? sender, ProjectsChange change) => OnPropertyChanged(nameof(DisconnectNote));

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        Projects.Read();
        OnPropertyChanged(nameof(DisconnectNote));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(Organization));
        OnPropertyChanged(nameof(HasToken));
        OnPropertyChanged(nameof(HasAzureCli));
        OnPropertyChanged(nameof(SignedInAs));
        OnPropertyChanged(nameof(SignInNote));
        OnPropertyChanged(nameof(HasSignInProblem));
        OnPropertyChanged(nameof(TokenNote));
        OnPropertyChanged(nameof(HasTokenProblem));
        ChangeProjectCommand.NotifyCanExecuteChanged();
        ReplaceTokenCommand.NotifyCanExecuteChanged();
        ChangeSignInCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        ClearCacheCommand.NotifyCanExecuteChanged();
    }
}
