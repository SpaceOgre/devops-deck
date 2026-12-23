using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Settings › Connection: the organisation (Switch opens Connect), the project with its team and team profile (changed
/// together in a dialog), the token (<see cref="TokenTabViewModel"/>, Replace), what is stored, and leaving. Project and
/// team are settings of this computer: nothing is changed in Azure DevOps.
/// </summary>
public sealed partial class ConnectionSettingsViewModel : ObservableObject, IDisposable
{
    /// <summary>The <c>--action</c> that opens "Replace the token".</summary>
    public const string ReplaceTokenActionName = "token:replace";

    /// <summary>The <c>--action</c> that opens "Change the project or team".</summary>
    public const string ChangeProjectActionName = "project:change";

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
        Project = ReadProject();
        services.Connection.PropertyChanged += OnConnectionChanged;
    }

    /// <summary>What the token can do.</summary>
    public TokenTabViewModel Token { get; }

    /// <summary>The project in use with its team and team profile, or null without a connection.</summary>
    [ObservableProperty]
    public partial ConnectedProject? Project { get; private set; }

    /// <summary>What Disconnect removes, in one line.</summary>
    public string DisconnectNote => Project?.Profile is null
        ? "Removes the token and all that was read from this computer"
        : "Removes the token, the team profile and all that was read from this computer";

    public bool IsConnected => _services.Connection.Current is not null;

    public string Organization => _services.Connection.Current?.Organization.BaseUri.AbsoluteUri.TrimEnd('/') ?? string.Empty;

    public string SignedInAs => _services.Connection.SignedInAs is { } name ? $"Signed in as {name}" : "Signed in";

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

    /// <summary>
    /// Asks through the action pipeline (a danger button; the dialog names what goes), disconnects on confirm and then
    /// opens Connect. Cancelled, nothing changes.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsConnected))]
    public async Task DisconnectAsync()
    {
        if (_services.Connection.Current is not { } current || !Disconnect.Check(_services.Connection).CanRun)
        {
            return;
        }

        var unsent = _services.Drafts.Select(d => d.Unsent).FirstOrDefault(u => u is not null);
        var outcome = await _services.Actions.RunAsync(Disconnect.Create(_services.Connection, current, unsent, _services.Claude.Files, _services.KeptProfile, _services.CommentDrafts.For(current.CacheKey)));

        // Also when something could not be deleted (the notice says what): the connection is gone all the same.
        if (outcome == ActionOutcome.Sent || (outcome == ActionOutcome.Failed && _services.Connection.Current is null))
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
        if (_services.Connection.Current is { } current && ClearCache.Check(_services.Connection).CanRun)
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
        Token.Dispose();
    }

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        Project = ReadProject();
        OnPropertyChanged(nameof(DisconnectNote));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(Organization));
        OnPropertyChanged(nameof(SignedInAs));
        OnPropertyChanged(nameof(TokenNote));
        OnPropertyChanged(nameof(HasTokenProblem));
        ChangeProjectCommand.NotifyCanExecuteChanged();
        ReplaceTokenCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        ClearCacheCommand.NotifyCanExecuteChanged();
    }

    private ConnectedProject? ReadProject() => _services.Connection.Current is { } current
        ? new ConnectedProject(current.Project, current.Team, _services.KeptProfile.Exists ? _services.KeptProfile.Name ?? "yes" : null)
        : null;
}

/// <summary>One project the app works in, with what belongs to it: its team and its team profile.</summary>
/// <param name="Name">The project.</param>
/// <param name="Team">The team in it.</param>
/// <param name="Profile">Its team profile's name (<c>yes</c> for one without a name), or null without one.</param>
public sealed record ConnectedProject(string Name, string Team, string? Profile)
{
    /// <summary>The line under the project: <c>Team: Alpha Team · Team profile: Sample</c>.</summary>
    public string Description => $"Team: {Team} · {(Profile is null ? "No team profile" : $"Team profile: {Profile}")}";
}
