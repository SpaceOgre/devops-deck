using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// Why there is no token from the Azure CLI, in the app's own words: nothing the Azure CLI wrote is ever in it.
/// </summary>
/// <param name="Message">What is wrong, in a sentence.</param>
/// <param name="Advice">What to do about it.</param>
/// <param name="Login">The sign-in that repairs it: it is run when the person presses for it, or copied. Null: none does.</param>
public closed record AzureCliProblem(string Message, string Advice, AzureCliLogin? Login = null)
{
    private const string SignIn = "Sign in to it, or use an access token.";

    private static readonly string[] _openings =
    [
        "The Azure CLI was not found", "You are not signed in to the Azure CLI.", "Your sign-in is for another company", "Your Azure CLI sign-in has expired.",
        "Microsoft Entra ID refused your Azure CLI sign-in", "Azure DevOps has no organisation at this address that your account can see.",
        "The Azure CLI took too long", "The Azure CLI gave an answer", "The Azure CLI is now signed in as someone else.", "Your Azure CLI sign-in could not be checked.",
    ];

    private const string OrToken = "or use an access token.";

    /// <summary>The kind of failure a request that could not be signed in is told as.</summary>
    public virtual AdoErrorKind Kind => AdoErrorKind.SignInRequired;

    /// <summary>All of it in one line, where the command has no box of its own.</summary>
    public string Text => $"{Message} {(Login is null ? Advice : $"Run {Login.Command} in a terminal, then try again.")}";

    /// <summary>There is no Azure CLI in the folders it is looked for in.</summary>
    public sealed record NotInstalled() : AzureCliProblem("The Azure CLI was not found on this computer.", $"Install it, {OrToken}");

    /// <summary>Nobody is signed in to it, or it wants the person to sign in again.</summary>
    /// <param name="Tenant">The tenant to sign in to, when signing in to any would not do.</param>
    public sealed record NotSignedIn(Guid? Tenant) : AzureCliProblem("You are not signed in to the Azure CLI.", SignIn, new AzureCliLogin(Tenant));

    /// <summary>Who is signed in to it is not known in the organisation's tenant.</summary>
    public sealed record OtherCompany(string Organization, Guid? Tenant)
        : AzureCliProblem($"Your sign-in is for another company than the one {Organization} belongs to.",
            "Sign in with your account there, or use an access token.", new AzureCliLogin(Tenant));

    /// <summary>There is a token, or a policy that gives none, and the organisation does not let it in.</summary>
    public sealed record NotLetIn(string Organization) : AzureCliProblem(
        $"{Organization} did not accept your Azure CLI sign-in.",
        "Your company may not allow it, or your account has no access there. An access token may still work.");

    /// <summary>It worked before, and the organisation refuses a token that the Azure CLI gave just now: signing in again gives no better one.</summary>
    public sealed record NoLongerLetIn(string Organization) : AzureCliProblem(
        $"{Organization} no longer accepts your Azure CLI sign-in.",
        "Your company may not allow it any more, or your account may have lost its access. An access token may still work.");

    /// <summary>It worked before, and does not any more.</summary>
    public sealed record Expired(Guid? Tenant) : AzureCliProblem("Your Azure CLI sign-in has expired.", "Sign in again to go on.", new AzureCliLogin(Tenant));

    /// <summary>It did not answer in time, and was ended.</summary>
    public sealed record TookTooLong() : AzureCliProblem("The Azure CLI took too long to answer.", $"Try again, {OrToken}");

    /// <summary>Microsoft Entra ID gave an error the app has no words for: its number finds what it means.</summary>
    public sealed record OtherError(int Number) : AzureCliProblem(
        $"Microsoft Entra ID refused your Azure CLI sign-in (AADSTS{Number}).", "An access token may still work.");

    /// <summary>There is no such organisation, as far as the person's account sees.</summary>
    public sealed record NoOrganization() : AzureCliProblem("Azure DevOps has no organisation at this address that your account can see.", "It may have been renamed or removed, or your account has lost its access.")
    {
        public override AdoErrorKind Kind => AdoErrorKind.NotFound;
    }

    /// <summary>It answered in a form the app does not know, or failed in a way it does not know.</summary>
    public sealed record NotUnderstood() : AzureCliProblem("The Azure CLI gave an answer the app does not understand.", $"Update the Azure CLI, {OrToken}");

    /// <summary>The organisation has no tenant: its people sign in with personal Microsoft accounts.</summary>
    public sealed record NoTenant(string Organization) : AzureCliProblem(
        $"{Organization} is not connected to Microsoft Entra ID, which this way to sign in needs.", "Use an access token.");

    /// <summary>
    /// The token is of another person than the one the connection is for. It is not used: the lists on the screen are the first
    /// person's, and what is sent would go in the other's name.
    /// </summary>
    public sealed record AnotherPerson(string Organization, Guid? Tenant) : AzureCliProblem(
        "The Azure CLI is now signed in as someone else.", "Sign in as before to go on. To work as the other person, disconnect in Settings and connect again: that removes your team profile and drafts from this computer.", new AzureCliLogin(Tenant));

    /// <summary>Nobody could be asked: no network, or Azure DevOps has a problem. It says nothing about the sign-in.</summary>
    public sealed record NotAsked(AdoErrorKind Why) : AzureCliProblem(
        "Your Azure CLI sign-in could not be checked.",
        Why == AdoErrorKind.Network ? "Check your connection and try again." : "Azure DevOps had a problem. Try again in a moment.")
    {
        public override AdoErrorKind Kind => Why;
    }

    /// <summary>Whether <paramref name="text"/> is one of these as <see cref="Text"/> says it: every list of a connection then says the same.</summary>
    public static bool IsIn(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return _openings.Any(o => text.StartsWith(o, StringComparison.Ordinal))
            || text.Contains(" did not accept your Azure CLI sign-in. Your company", StringComparison.Ordinal)
            || text.Contains(" no longer accepts your Azure CLI sign-in. Your company", StringComparison.Ordinal);
    }
}
