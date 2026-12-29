using System.Net;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.AzureDevOps;

/// <summary>What went wrong with an Azure DevOps call, so the UI can react without parsing messages.</summary>
public enum AdoErrorKind
{
    /// <summary>
    /// The token is missing or expired: Azure DevOps answered with HTTP 203 or an HTML sign-in page
    /// instead of JSON.
    /// </summary>
    SignInRequired,

    /// <summary>HTTP 401: the credentials were rejected (wrong, expired or revoked token).</summary>
    Unauthorized,

    /// <summary>HTTP 403: signed in, but the token lacks a scope or the user lacks a permission.</summary>
    Forbidden,

    /// <summary>HTTP 404: the organisation, project, team or item does not exist (or is not visible).</summary>
    NotFound,

    /// <summary>HTTP 429 (or 503 with <c>Retry-After</c>) after the bounded retries ran out.</summary>
    RateLimited,

    /// <summary>HTTP 5xx: a problem on Azure DevOps's side.</summary>
    Server,

    /// <summary>No answer: the network is down, the host could not be reached or the request timed out.</summary>
    Network,

    /// <summary>A write refused by the client itself: the item is in another project than the connected one. Nothing was sent.</summary>
    OtherProject,

    /// <summary>Anything else: another status code, or a body that is not the JSON shape expected.</summary>
    Unexpected,
}

/// <summary>
/// The one exception the client throws for a failed call. <see cref="Exception.Message"/> is safe to show
/// to the user: it never contains the token or the <c>Authorization</c> header.
/// </summary>
public sealed class AdoApiException : Exception
{
    /// <summary>How the message of a token that is not accepted begins; what Azure DevOps says may follow.</summary>
    public const string TokenNotAccepted =
        "Azure DevOps did not accept your credentials (HTTP 401). The personal access token may be wrong, expired or revoked.";

    /// <summary>As <see cref="TokenNotAccepted"/>, for an Azure CLI sign-in.</summary>
    public const string CliSignInNotAccepted = "Azure DevOps did not accept your Azure CLI sign-in (HTTP 401).";

    /// <summary>Creates the exception.</summary>
    public AdoApiException(
        AdoErrorKind kind,
        string message,
        HttpStatusCode? statusCode = null,
        string? requestPath = null,
        string? serverMessage = null,
        string? typeKey = null,
        TimeSpan? retryAfter = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        StatusCode = statusCode;
        RequestPath = requestPath;
        ServerMessage = serverMessage;
        TypeKey = typeKey;
        RetryAfter = retryAfter;
    }

    /// <summary>What went wrong.</summary>
    public AdoErrorKind Kind { get; }

    /// <summary>The HTTP status, when there was a response.</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>How the request was signed in, where the failure is about that: what to do about it differs.</summary>
    public AdoSignIn SignIn { get; init; }

    /// <summary>The request was never sent: the client stopped before it (the project check, or no sign-in to send it with).</summary>
    public bool NothingWasSent { get; init; }

    /// <summary>The request was answered with a redirect and is one that follows none: what it asked for was not done.</summary>
    public bool IsRedirectNotFollowed { get; init; }

    /// <summary>
    /// Whether a write that failed with this may still have been carried out. No for a stated refusal (a 4xx answer, a 429 included) and
    /// for a sign-in page (HTTP 203, or HTML instead of JSON: the request never reached the service), nor for a redirect of a request
    /// that follows none. Yes for everything
    /// else: no answer, a timeout (also a 408 answer), a 5xx, a redirect, and a success whose answer could not be read. The one place this is
    /// decided; an action asks it before it says "nothing was sent" or invites a second try.
    /// </summary>
    public bool WriteMayHaveArrived =>
        !NothingWasSent && !IsRedirectNotFollowed && Kind != AdoErrorKind.SignInRequired
        && StatusCode is null or < HttpStatusCode.BadRequest or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError;

    /// <summary>
    /// Whether a write that failed with this was carried out all the same: Azure DevOps answered with a success (2xx), but
    /// the answer could not be read. Never for a sign-in page. A narrower question than <see cref="WriteMayHaveArrived"/>.
    /// </summary>
    public bool WriteWasAccepted => WriteMayHaveArrived && (int?)StatusCode is >= 200 and < 300;

    /// <summary>The method and path called, without host or query string, for example <c>GET _apis/projects</c>.</summary>
    public string? RequestPath { get; }

    /// <summary>The <c>message</c> of Azure DevOps's JSON error body, when there was one.</summary>
    public string? ServerMessage { get; }

    /// <summary>The <c>typeKey</c> of Azure DevOps's JSON error body, for example <c>ProjectDoesNotExistWithNameException</c>.</summary>
    public string? TypeKey { get; }

    /// <summary>For <see cref="AdoErrorKind.RateLimited"/>: how long Azure DevOps asked us to wait.</summary>
    public TimeSpan? RetryAfter { get; }
}
