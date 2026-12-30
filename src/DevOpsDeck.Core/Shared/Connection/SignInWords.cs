using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// The words for how the person is signed in. Only an access token has scopes and can be replaced: with the Azure CLI there is
/// the person's own account, and a text that spoke of a token would send them after something they do not have.
/// </summary>
public static class SignInWords
{
    extension(AdoSignIn signIn)
    {
        /// <summary>Whether there is a token of the person's own making, with scopes.</summary>
        public bool HasScopes => signIn != AdoSignIn.AzureCli;

        /// <summary>Who sees or does not see something: "the token" or "your account".</summary>
        public string Who => signIn.HasScopes ? "the token" : "your account";

        /// <summary>Why something was refused: the token's scope, or else what the person may not do; only the latter without scopes.</summary>
        /// <param name="scope">The scope as the page of tokens names it (<see cref="TokenScope.Label"/>).</param>
        /// <param name="person">What the person may lack: <c>you may not change this wiki</c>.</param>
        public string Lacks(string scope, string person) => signIn.HasScopes ? $"the token needs {scope}, or {person}" : person;
    }
}
