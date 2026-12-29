using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>One clear sentence per kind of failure, for the Connect screen and the connection check.</summary>
public static class ConnectionErrors
{
    public static string Describe(AdoApiException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception.SignIn == AdoSignIn.AzureCli && (exception.NothingWasSent || exception.Kind is AdoErrorKind.SignInRequired or AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden))
        {
            // It says what is wrong with the sign-in and how to repair it; there is no token to replace or give a scope.
            return exception.Message;
        }

        var who = exception.SignIn == AdoSignIn.AzureCli ? "your account" : "the token";
        return exception.Kind switch
        {
            AdoErrorKind.SignInRequired or AdoErrorKind.Unauthorized =>
                "Azure DevOps did not accept the token: it is wrong, expired or revoked. Create a new one and try again.",
            AdoErrorKind.Forbidden =>
                "The token works but lacks a scope this needs. Give it the scopes the app needs and try again.",
            AdoErrorKind.NotFound =>
                $"Azure DevOps has no organisation, project or team at this address that {who} can see. Check the URL.",
            AdoErrorKind.Network =>
                "Azure DevOps could not be reached. Check that you are online (and on the VPN, if your organisation needs it).",
            AdoErrorKind.RateLimited =>
                "Azure DevOps is limiting requests from this account right now. Wait a minute and try again.",
            AdoErrorKind.Server =>
                "Azure DevOps had a problem on its side. Try again in a moment.",
            AdoErrorKind.OtherProject or AdoErrorKind.Unexpected => $"Azure DevOps gave an answer the app did not expect: {exception.Message}",
        };
    }
}
