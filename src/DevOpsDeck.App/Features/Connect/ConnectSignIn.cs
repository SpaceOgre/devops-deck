using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Connect;

/// <summary>What checking the second step gave: who is signed in and what they see, or why nobody is.</summary>
internal union ConnectCheck(ConnectSignedIn, ConnectRefused);

/// <param name="Http">Signed in, for the last step's reads.</param>
/// <param name="Me">Whose sign-in it is.</param>
/// <param name="Projects">At least one.</param>
internal sealed record ConnectSignedIn(AdoHttp Http, ConnectionIdentity Me, IReadOnlyList<ConnectOption> Projects);

/// <param name="Text">What to say; null when <see cref="ConnectSignIn.Cli"/> shows it.</param>
/// <param name="IsAddress">There is no such organisation: that is the first step's.</param>
internal sealed record ConnectRefused(string? Text, bool IsAddress = false);

/// <summary>
/// The second step's two ways to sign in, the access token first, and the check of the one chosen. A sign-in with the Azure CLI
/// is held here until the connection is saved with it (<see cref="Take"/>), and ended when it is not.
/// </summary>
public sealed partial class ConnectSignIn : ObservableObject, IDisposable
{
    /// <summary><c>--action</c> name: choose the Azure CLI.</summary>
    public const string AzureCliAction = "connect:way:azure-cli";

    /// <summary><c>--action</c> name: choose an access token.</summary>
    public const string TokenAction = "connect:way:token";

    /// <summary><c>--action</c> name, in fixture mode only: press "Sign in…".</summary>
    public const string SignInAction = "azure-cli:sign-in";

    private readonly ConnectionService _connection;
    private readonly Action _chosen;
    private AzureCliCredential? _held;

    /// <param name="connection">Makes the transports.</param>
    /// <param name="actions">Copies and opens the browser.</param>
    /// <param name="openLink">Opens an address in the browser.</param>
    /// <param name="check">Presses Check it.</param>
    /// <param name="chosen">The other way was chosen: a check of the one before is over.</param>
    public ConnectSignIn(ConnectionService connection, ActionPipeline actions, Func<Uri, Task<bool>> openLink, Func<Task> check, Action chosen)
    {
        ArgumentNullException.ThrowIfNull(connection);
        (_connection, _chosen) = (connection, chosen);
        Cli = new AzureCliWay(connection.AzureCli, actions, openLink, check);
    }

    /// <summary>What the Azure CLI's half shows.</summary>
    public AzureCliWay Cli { get; }

    /// <summary>Whether the Azure CLI is chosen in place of an access token.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToken))]
    public partial bool IsAzureCli { get; private set; }

    public bool IsToken => !IsAzureCli;

    /// <summary>The way of the sign-in that was checked, or would be.</summary>
    internal AdoSignIn Kind => IsAzureCli ? AdoSignIn.AzureCli : AdoSignIn.AccessToken;

    [RelayCommand]
    public void UseToken() => IsAzureCli = false;

    [RelayCommand]
    public void UseAzureCli() => IsAzureCli = true;

    partial void OnIsAzureCliChanged(bool value)
    {
        Cli.StopWaiting();
        Cli.Show(null);
        _chosen();
    }

    /// <summary>Chooses a way as <c>--action</c> does; false for another name.</summary>
    public bool StartAction(string name)
    {
        if (string.Equals(name, AzureCliAction, StringComparison.OrdinalIgnoreCase))
        {
            UseAzureCli();
            return true;
        }

        if (string.Equals(name, TokenAction, StringComparison.OrdinalIgnoreCase))
        {
            UseToken();
            return true;
        }

        if (string.Equals(name, SignInAction, StringComparison.OrdinalIgnoreCase) && Cli.SignInCommand.CanExecute(null))
        {
            Cli.SignInCommand.Execute(null);
            return true;
        }

        return false;
    }

    /// <summary>Asks Azure DevOps whose sign-in it is and which projects it can see. Throws only when it was stopped.</summary>
    internal async Task<ConnectCheck> CheckAsync(AdoOrganization organization, string token, CancellationToken stop)
    {
        // What was wrong stays on the screen until there is an answer.
        DropHeld();
        AdoHttp http;
        if (IsAzureCli)
        {
            switch (await _connection.AzureCli.TryAsync(organization, stop))
            {
                case AzureCliCredential credential:
                    _held = credential;
                    Cli.Show(null);
                    http = _connection.AzureCli.CreateHttp(organization, credential);
                    break;
                case AzureCliProblem.NoOrganization problem:
                    stop.ThrowIfCancellationRequested();
                    Cli.Show(null);
                    return new ConnectRefused($"{problem.Message} Check the URL.", IsAddress: true);
                case AzureCliProblem problem:
                    stop.ThrowIfCancellationRequested();
                    Cli.Show(problem);
                    return new ConnectRefused(null);
                default:
                    throw new System.Diagnostics.UnreachableException();
            }
        }
        else
        {
            http = _connection.CreateHttp(organization, token);
        }

        var isIn = false;
        try
        {
            stop.ThrowIfCancellationRequested();
            var core = new CoreClient(http);
            var me = (await core.GetConnectionDataAsync(stop)).AuthenticatedUser;
            var projects = await ConnectionSwitcher.ListProjectsAsync(core, stop);
            stop.ThrowIfCancellationRequested();
            if (projects.Count == 0)
            {
                return new ConnectRefused(http.SignIn.HasScopes
                    ? $"The token was accepted, but it can see no projects in {organization.Name}. It needs {TokenScopes.ProjectAndTeam.Label}, and you must be a member of a project."
                    : $"Your Azure CLI sign-in works, but your account can see no projects in {organization.Name}. You must be a member of a project.");
            }

            isIn = true;
            return new ConnectSignedIn(http, me, projects);
        }
        catch (AdoApiException ex)
        {
            stop.ThrowIfCancellationRequested();
            return new ConnectRefused(ConnectionErrors.Describe(ex), IsAddress: ex.Kind == AdoErrorKind.NotFound);
        }
        finally
        {
            if (!isIn)
            {
                DropHeld();
            }
        }
    }

    /// <summary>The checked sign-in with the Azure CLI for the connection that is saved with it, or null with a token. Give it back when that fails.</summary>
    internal AzureCliCredential? Take()
    {
        var held = _held;
        _held = null;
        return held;
    }

    /// <summary>The save failed: it is still this step's.</summary>
    internal void GiveBack(AzureCliCredential? credential) => _held = credential;

    /// <summary>The sign-in that was checked is no longer meant.</summary>
    internal void Forget()
    {
        DropHeld();
        Cli.Show(null);
    }

    internal void DropHeld()
    {
        _held?.Dispose();
        _held = null;
    }

    public void Dispose()
    {
        Cli.Dispose();
        Forget();
    }
}
