using System.Net.Http.Headers;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Requests;

/// <summary>The app tried to send something that it may not. Nothing was sent.</summary>
public sealed class RequestRefusedException(string method, string where)
    : InvalidOperationException($"The phone app did not send a {method} to {where}: it is not in its list of reads, and not a write that was just allowed.");

/// <summary>
/// The only way out of the phone app: every request of every client goes through it, and it sends two kinds. A read that is in
/// <see cref="PhoneRequests.All"/> for this organisation. And a write that is in <see cref="PhoneWrites.All"/>, body included,
/// when <see cref="Writing.SendStep"/> has just allowed exactly that request, once (<see cref="WritePermit"/>); a run of a pipeline
/// only when the team profile of now has it (<see cref="ProfileRuns"/>) and Start deployments is on. Anything else is
/// refused before it is sent, whatever the code above it asks for. No redirect is followed either
/// (<see cref="Connection.PhoneSession.Network"/>), so nothing goes on to an address that was not checked here; one to a sign-in
/// page means that the token is not accepted.
/// </summary>
public sealed class RequestGuard : DelegatingHandler
{
    private static readonly HashSet<string> _signInHosts =
        new(["login.microsoftonline.com", "login.windows.net", "login.live.com"], StringComparer.OrdinalIgnoreCase);

    private readonly AdoOrganization _organisation;
    private readonly string? _project;
    private readonly WritePermit? _permit;
    private readonly Func<ConnectionProfile?>? _deploysWith;

    /// <param name="organisation">The connected organisation.</param>
    /// <param name="project">The connected project, which alone may be searched and written to; null while none is chosen.</param>
    /// <param name="permit">What says which write may go; null: none ever.</param>
    /// <param name="inner">What sends.</param>
    /// <param name="deploysWith">The team profile that says which runs may be started, asked for each; null, or without an answer: none.</param>
    internal RequestGuard(AdoOrganization organisation, string? project, WritePermit? permit, HttpMessageHandler inner, Func<ConnectionProfile?>? deploysWith = null)
        : base(inner)
    {
        _organisation = organisation ?? throw new ArgumentNullException(nameof(organisation));
        _project = project;
        _permit = permit;
        _deploysWith = deploysWith;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IsRead(request))
        {
            return Answer(request, await base.SendAsync(request, cancellationToken).ConfigureAwait(false));
        }

        if (!await IsAllowedWriteAsync(request, cancellationToken).ConfigureAwait(false))
        {
            throw Refused(request);
        }

        try
        {
            return Answer(request, await base.SendAsync(request, cancellationToken).ConfigureAwait(false));
        }
        catch (HttpRequestException ex) when (IsBeforeSending(ex.HttpRequestError))
        {
            throw new AdoApiException(AdoErrorKind.Network, "There was no connection to Azure DevOps, so nothing was sent.", innerException: ex) { NothingWasSent = true };
        }
    }

    // The clients never use this one, so no write goes this way.
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return IsRead(request) ? Answer(request, base.Send(request, cancellationToken)) : throw Refused(request);
    }

    // Azure DevOps answers a token it does not accept with a page to sign in at, or with the way to one. Any other
    // redirect goes on as it is: the client makes an error of it.
    private static HttpResponseMessage Answer(HttpRequestMessage request, HttpResponseMessage response)
    {
        if ((int)response.StatusCode is < 300 or >= 400 || response.Headers.Location is not { } to || !IsSignIn(new Uri(request.RequestUri!, to)))
        {
            return response;
        }

        var status = response.StatusCode;
        response.Dispose();
        throw new AdoApiException(AdoErrorKind.SignInRequired, "Azure DevOps asked to sign in: the token is missing, wrong or has expired.", status);
    }

    // There was no connection yet to send anything on. Any other failure of a write leaves open whether it arrived.
    private static bool IsBeforeSending(HttpRequestError error) => error is
        HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError;

    private static bool IsSignIn(Uri to) =>
        _signInHosts.Contains(to.Host) || to.Segments.Any(s => s.Trim('/').Equals("_signin", StringComparison.OrdinalIgnoreCase));

    // A server may read one of these instead of the method: a POST that reads could become a PATCH.
    private static bool NamesAnotherMethod(HttpRequestMessage request) =>
        IsIn(request.Headers) || request.Content is { } content && IsIn(content.Headers);

    private static bool IsIn(HttpHeaders headers) => headers.NonValidated.Any(h => h.Key.Contains("Method", StringComparison.OrdinalIgnoreCase));

    // Never the address: a query may hold what the user searched for.
    private static RequestRefusedException Refused(HttpRequestMessage request) =>
        new(request.Method.Method, request.RequestUri is { IsAbsoluteUri: true } to ? to.Host : "an address without a host");

    private bool IsRead(HttpRequestMessage request) =>
        request.RequestUri is { IsAbsoluteUri: true } uri
        && !NamesAnotherMethod(request)
        && PhoneRequests.Find(_organisation, _project, request.Method.Method, uri) is not null;

    // The permit is used up first, whatever else is wrong with the request: what was allowed is this try, not the next one. A GET
    // is no try to write, so one that is not listed, at the same moment, is refused and takes nothing from the write.
    private async Task<bool> IsAllowedWriteAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (_permit is null || request.Method == HttpMethod.Get)
        {
            return false;
        }

        var body = request.Content is { } content ? await content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false) : [];
        return request.RequestUri is { IsAbsoluteUri: true } uri
            && _permit.Take(request.Method.Method, uri, body)
            && !NamesAnotherMethod(request)
            && PhoneWrites.Find(_organisation, _project, request.Method.Method, uri, body) is { } write
            && request.Content?.Headers.ContentType?.MediaType == write.MediaType
            && (!PhoneWrites.NeedStartDeployments.Contains(write.Request.For)
                || _deploysWith?.Invoke() is { } profile && ProfileRuns.Allows(profile, uri, body));
    }
}
