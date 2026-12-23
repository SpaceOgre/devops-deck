using System.Net.Http.Headers;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Requests;

/// <summary>The app tried to send something that is not in <see cref="PhoneRequests.All"/>. Nothing was sent.</summary>
public sealed class RequestRefusedException(string method, string where)
    : InvalidOperationException($"The phone app only reads: a {method} to {where} is not in its list of requests, so it was not sent.");

/// <summary>
/// The only way out of the phone app: every request of every client goes through it, and one that is not in
/// <see cref="PhoneRequests.All"/> for this organisation is refused before it is sent. So a write cannot leave the phone,
/// whatever the code above it asks for. No redirect is followed either (<see cref="Connection.PhoneSession.Network"/>), so
/// nothing goes on to an address that was not checked here; one to a sign-in page means that the token is not accepted.
/// </summary>
public sealed class ReadOnlyHandler : DelegatingHandler
{
    private static readonly HashSet<string> _signInHosts =
        new(["login.microsoftonline.com", "login.windows.net", "login.live.com"], StringComparer.OrdinalIgnoreCase);

    private readonly AdoOrganization _organisation;
    private readonly string? _project;

    /// <param name="organisation">The connected organisation.</param>
    /// <param name="project">The connected project, which alone may be searched; null while none is chosen.</param>
    /// <param name="inner">What sends.</param>
    public ReadOnlyHandler(AdoOrganization organisation, string? project, HttpMessageHandler inner)
        : base(inner)
    {
        _organisation = organisation ?? throw new ArgumentNullException(nameof(organisation));
        _project = project;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Check(request);
        return Answer(request, await base.SendAsync(request, cancellationToken).ConfigureAwait(false));
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Check(request);
        return Answer(request, base.Send(request, cancellationToken));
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

    private static bool IsSignIn(Uri to) =>
        _signInHosts.Contains(to.Host) || to.Segments.Any(s => s.Trim('/').Equals("_signin", StringComparison.OrdinalIgnoreCase));

    // A server may read one of these instead of the method: a POST that reads could become a PATCH.
    private static bool NamesAnotherMethod(HttpHeaders? headers) =>
        headers?.NonValidated.Any(h => h.Key.Contains("Method", StringComparison.OrdinalIgnoreCase)) == true;

    private void Check(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RequestUri is not { IsAbsoluteUri: true } uri
            || NamesAnotherMethod(request.Headers)
            || NamesAnotherMethod(request.Content?.Headers)
            || PhoneRequests.Find(_organisation, _project, request.Method.Method, uri) is null)
        {
            // Never the address: a query may hold what the user searched for.
            throw new RequestRefusedException(request.Method.Method, request.RequestUri is { IsAbsoluteUri: true } to ? to.Host : "an address without a host");
        }
    }
}
