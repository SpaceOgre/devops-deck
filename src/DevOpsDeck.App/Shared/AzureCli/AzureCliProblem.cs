using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// Why there is no token from the Azure CLI, in the app's own words: nothing the Azure CLI wrote is ever in it.
/// </summary>
/// <param name="Message">What is wrong, in a sentence.</param>
/// <param name="Advice">What to do about it.</param>
/// <param name="Command">The command that repairs it, for the person to copy: the app never runs it. Null: none does.</param>
public closed record AzureCliProblem(string Message, string Advice, string? Command = null)
{
    private const string RunIt = "Run this in a terminal, then check again.";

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
    public string Text => $"{Message} {(Command is null ? Advice : $"Run {Command} in a terminal, then try again.")}";

    /// <summary>There is no Azure CLI in the folders it is looked for in.</summary>
    public sealed record NotInstalled() : AzureCliProblem("The Azure CLI was not found on this computer.", $"Install it, {OrToken}");

    /// <summary>Nobody is signed in to it, or it wants the person to sign in again.</summary>
    /// <param name="Tenant">The tenant to sign in to, when signing in to any would not do.</param>
    public sealed record NotSignedIn(Guid? Tenant) : AzureCliProblem("You are not signed in to the Azure CLI.", RunIt, Login(Tenant));

    /// <summary>Who is signed in to it is not known in the organisation's tenant.</summary>
    public sealed record OtherCompany(string Organization, Guid? Tenant)
        : AzureCliProblem($"Your sign-in is for another company than the one {Organization} belongs to.", RunIt, Login(Tenant));

    /// <summary>There is a token, or a policy that gives none, and the organisation does not let it in.</summary>
    public sealed record NotLetIn(string Organization) : AzureCliProblem(
        $"{Organization} did not accept your Azure CLI sign-in.",
        "Your company may not allow it, or your account has no access there. An access token may still work.");

    /// <summary>It worked before, and does not any more.</summary>
    public sealed record Expired(Guid? Tenant) : AzureCliProblem("Your Azure CLI sign-in has expired.", RunIt, Login(Tenant));

    /// <summary>It did not answer in time, and was ended.</summary>
    public sealed record TookTooLong() : AzureCliProblem("The Azure CLI took too long to answer.", $"Try again, {OrToken}");

    /// <summary>Microsoft Entra ID gave an error the app has no words for: its number finds what it means.</summary>
    public sealed record OtherError(int Number) : AzureCliProblem(
        $"Microsoft Entra ID refused your Azure CLI sign-in (AADSTS{Number}).", "An access token may still work.");

    /// <summary>There is no such organisation, as far as the person's account sees.</summary>
    public sealed record NoOrganization() : AzureCliProblem("Azure DevOps has no organisation at this address that your account can see.", "Check the URL.")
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
        "The Azure CLI is now signed in as someone else.", $"Sign in as before, or connect to {Organization} again.", Login(Tenant));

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
            || text.Contains(" did not accept your Azure CLI sign-in. Your company", StringComparison.Ordinal);
    }

    private static string Login(Guid? tenant) => tenant is { } id ? $"az login --tenant {id:D}" : "az login";
}
