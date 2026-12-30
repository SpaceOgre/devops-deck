using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Shell.Fixtures;

/// <summary>
/// Fixture mode's Azure CLI: invented, it starts no process and opens no window. It gives a dummy token until
/// <c>--action azure-cli:&lt;state&gt;</c> names what is wrong (<see cref="States"/>). After a press on "Sign in…" it says on
/// the console what a window would run, waits a while as for a person, and works.
/// </summary>
public sealed class FixtureAzureCli(TimeProvider time, TextWriter console) : IAzureCli
{
    /// <summary>What the names of its <c>--action</c>s start with.</summary>
    public const string ActionPrefix = "azure-cli:";

    /// <summary>The <c>--action</c> that presses "Sign in…" in what is shown: the dialog, the line at the top, or Connect.</summary>
    public const string SignInAction = ActionPrefix + "sign-in";

    /// <summary>The <c>--action</c> that presses the button of the dialog that changes the way to sign in.</summary>
    public const string CheckAction = ActionPrefix + "check";

    /// <summary>The invented tenant.</summary>
    public static readonly Guid Tenant = Guid.Parse("11111111-2222-3333-4444-555555555555");

    /// <summary>Longer than a screenshot waits.</summary>
    private static readonly TimeSpan _window = TimeSpan.FromSeconds(20);

    private string _state = "works";

    /// <summary>Whether its token is one Azure DevOps lets in: not while something is wrong (<see cref="FixtureHandler.RefusesBearer"/>).</summary>
    public bool Works => !States.ContainsKey(_state);

    /// <summary>What the action before this started; a screenshot waits for it.</summary>
    internal Task Started { get; private set; } = Task.CompletedTask;

    /// <summary>What can be wrong, by the name of its state.</summary>
    public static IReadOnlyDictionary<string, Func<string, AzureCliProblem>> States { get; } = new Dictionary<string, Func<string, AzureCliProblem>>(StringComparer.OrdinalIgnoreCase)
    {
        ["not-installed"] = _ => new AzureCliProblem.NotInstalled(),
        ["not-signed-in"] = _ => new AzureCliProblem.NotSignedIn(null),
        ["other-company"] = name => new AzureCliProblem.OtherCompany(name, Tenant),
        ["not-let-in"] = name => new AzureCliProblem.NotLetIn(name),
        ["no-longer-let-in"] = name => new AzureCliProblem.NoLongerLetIn(name),
        ["other-error"] = _ => new AzureCliProblem.OtherError(50196),
        ["no-organisation"] = _ => new AzureCliProblem.NoOrganization(),
        ["no-tenant"] = name => new AzureCliProblem.NoTenant(name),
        ["too-long"] = _ => new AzureCliProblem.TookTooLong(),
        ["not-understood"] = _ => new AzureCliProblem.NotUnderstood(),
        ["no-answer"] = _ => new AzureCliProblem.NotAsked(AdoErrorKind.Network),
        ["another-person"] = name => new AzureCliProblem.AnotherPerson(name, Tenant),
        ["expired"] = _ => new AzureCliProblem.Expired(Tenant),
    };

    public Task<AzureCliAnswer> AskAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        return Task.FromResult<AzureCliAnswer>(States.TryGetValue(_state, out var problem)
            ? problem(organization.Name)
            : new AzureCliToken(FixtureMode.Token, time.GetUtcNow().AddHours(1)));
    }

    public async Task<AzureCliWindow> SignInAsync(AzureCliLogin login, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(login);
        await console.WriteLineAsync($"Fixture mode: would open a window that runs {login.Command}.".AsMemory(), cancellationToken);
        await Task.Delay(_window, cancellationToken);
        _state = "works";
        return AzureCliWindow.Closed;
    }

    /// <summary>Runs one of its <c>--action</c>s; null when it is not for this one.</summary>
    internal bool? Start(string name, AppServices services)
    {
        if (!name.StartsWith(ActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(name, CheckAction, StringComparison.OrdinalIgnoreCase))
        {
            return Press(services.ReplaceToken.Current?.CheckCommand);
        }

        if (string.Equals(name, SignInAction, StringComparison.OrdinalIgnoreCase))
        {
            // Without a dialog or a line it is Connect's.
            return (services.ReplaceToken.Current?.Cli ?? services.SignInLine.Shown?.Way) is { } way ? Press(way.SignInCommand) : null;
        }

        var state = name[ActionPrefix.Length..];
        if (state != "works" && !States.ContainsKey(state))
        {
            return false;
        }

        _state = state;
        if (services.Connection.CliSignIn is { } signIn)
        {
            Started = DoubtAsync(signIn);
        }

        return true;
    }

    // As when Azure DevOps refuses the token there is: the CLI is asked for another.
    private static async Task DoubtAsync(AzureCliCredential signIn)
    {
        try
        {
            signIn.Refused(await signIn.GetAuthorizationAsync(CancellationToken.None));
            await signIn.GetAuthorizationAsync(CancellationToken.None);
        }
        catch (AdoSignInException)
        {
            // It does not work now, or did not before: then it is asked as after a press.
            await signIn.TryAgainAsync();
        }
    }

    private static bool Press(System.Windows.Input.ICommand? command)
    {
        if (command?.CanExecute(null) != true)
        {
            return false;
        }

        command.Execute(null);
        return true;
    }
}
