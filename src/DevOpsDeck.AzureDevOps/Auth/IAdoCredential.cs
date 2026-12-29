using System.Net.Http.Headers;
using System.Text;

namespace DevOpsDeck.AzureDevOps.Auth;

/// <summary>
/// Supplies the <c>Authorization</c> header for one request. <see cref="AdoHttp"/> asks for it on every
/// request (never storing it on a shared <see cref="HttpClient"/>), so a credential whose token expires
/// (an Azure CLI sign-in) can hand out a fresh one each time.
/// </summary>
public interface IAdoCredential
{
    /// <summary>How the person signed in, for what a failure says to do.</summary>
    AdoSignIn SignIn => AdoSignIn.AccessToken;

    /// <summary>
    /// Returns the header value to send with the next request. It may wait for a new token, so the request it is for has not
    /// been sent yet. Throws <see cref="AdoSignInException"/> when there is none to be had.
    /// </summary>
    ValueTask<AuthenticationHeaderValue> GetAuthorizationAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Told that the organisation itself did not accept <paramref name="sent"/>. True when a request sent again would go with
    /// something that was looked at since, so a read is worth sending once more; false for a credential that never changes.
    /// It does not wait.
    /// </summary>
    bool Refused(AuthenticationHeaderValue sent) => false;

    /// <summary>
    /// Replaces every occurrence of the secret (in any form it is sent in) in <paramref name="text"/>, so
    /// text echoed back by the server can be shown to the user or logged.
    /// </summary>
    string Redact(string text);
}

/// <summary>A personal access token, sent as HTTP Basic with an empty user name.</summary>
public sealed class PatCredential : IAdoCredential
{
    private readonly string _token;
    private readonly AuthenticationHeaderValue _header;

    /// <summary>Creates the credential for <paramref name="personalAccessToken"/>.</summary>
    public PatCredential(string personalAccessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(personalAccessToken);
        _token = personalAccessToken.Trim();
        _header = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + _token)));
    }

    /// <inheritdoc />
    public ValueTask<AuthenticationHeaderValue> GetAuthorizationAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(_header);

    /// <inheritdoc />
    public string Redact(string text) => SecretRedaction.Redact(text, _token, _header.Parameter);

    /// <summary>Never shows the token.</summary>
    public override string ToString() => "PatCredential(***)";
}

/// <summary>An OAuth / Entra access token, sent as <c>Bearer</c>.</summary>
public sealed class BearerCredential : IAdoCredential
{
    private readonly string _token;

    /// <summary>Creates the credential for <paramref name="accessToken"/>.</summary>
    public BearerCredential(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        _token = accessToken.Trim();
    }

    /// <inheritdoc />
    public ValueTask<AuthenticationHeaderValue> GetAuthorizationAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(new AuthenticationHeaderValue("Bearer", _token));

    /// <inheritdoc />
    public string Redact(string text) => SecretRedaction.Redact(text, _token, null);

    /// <summary>Never shows the token.</summary>
    public override string ToString() => "BearerCredential(***)";
}

internal static class SecretRedaction
{
    public const string Mask = "***";

    public static string Redact(string text, string secret, string? encodedSecret)
    {
        var result = text.Replace(secret, Mask, StringComparison.Ordinal);
        return encodedSecret is null ? result : result.Replace(encodedSecret, Mask, StringComparison.Ordinal);
    }
}
