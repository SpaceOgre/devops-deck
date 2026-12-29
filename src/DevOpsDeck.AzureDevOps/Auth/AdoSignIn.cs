namespace DevOpsDeck.AzureDevOps.Auth;

/// <summary>How a person signed in to Azure DevOps.</summary>
public enum AdoSignIn
{
    /// <summary>With a personal access token, which has scopes and which they replace themselves.</summary>
    AccessToken,

    /// <summary>With their sign-in in the Azure CLI, which has no scopes: it may do what the person may do.</summary>
    AzureCli,
}

/// <summary>
/// There is nothing to sign a request in with, so it was not sent. <see cref="AdoHttp"/> turns it into an
/// <see cref="AdoApiException"/>. The message is a whole sentence for the user and holds nothing of a token.
/// </summary>
public sealed class AdoSignInException(AdoErrorKind kind, string message) : Exception(message)
{
    /// <summary>What kind of failure it is: <see cref="AdoErrorKind.SignInRequired"/>, or why nobody could be asked.</summary>
    public AdoErrorKind Kind { get; } = kind;
}
