using System.Net.Http.Headers;

namespace DevOpsDeck.AzureDevOps;

/// <summary>The organisation is connected to this Microsoft Entra tenant.</summary>
public sealed record EntraTenant(Guid Id);

/// <summary>The organisation says that it belongs to no tenant: its people sign in with personal Microsoft accounts.</summary>
public sealed record NoEntraTenant;

/// <summary>It could not be asked, or its answer names no tenant.</summary>
public sealed record TenantNotSaid;

/// <summary>What an organisation answers about its Microsoft Entra tenant.</summary>
public union TenantAnswer(EntraTenant, NoEntraTenant, TenantNotSaid);

/// <summary>
/// Asks an organisation which Microsoft Entra tenant it belongs to, as Microsoft's Git Credential Manager does: a HEAD of the
/// organisation's own address, whose answer names the tenant in its headers whatever its status is. The request carries no
/// credential, goes to that address only and follows no redirect. Only an id that parses as a GUID is taken from the answer.
/// </summary>
public static class OrganizationTenant
{
    /// <summary>The answer's header with the tenant's id; all zeros without one.</summary>
    public const string TenantHeader = "X-VSS-ResourceTenant";

    /// <summary>Asks <paramref name="organization"/>, giving up after <paramref name="limit"/>. Only a cancelled caller makes it throw.</summary>
    public static async Task<TenantAnswer> AskAsync(
        HttpClient http, AdoOrganization organization, TimeSpan limit, AdoRequestCount? sent = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(organization);
        using var request = new HttpRequestMessage(HttpMethod.Head, organization.BaseUri)
        {
            Version = http.DefaultRequestVersion,
            VersionPolicy = http.DefaultVersionPolicy,
        };
        request.Options.Set(AdoHttp.NoRedirects, true);
        request.Headers.UserAgent.Add(AdoHttp.UserAgent);

        // Asks for a 401 in place of the redirect to the sign-in page. The headers read here are expected on both.
        request.Headers.Add("X-TFS-FedAuthRedirect", "Suppress");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(limit);
        try
        {
            sent?.Add();
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false);
            return Read(response.Headers);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new TenantNotSaid();
        }
    }

    private static TenantAnswer Read(HttpResponseHeaders headers)
    {
        Guid[] named = [.. headers.TryGetValues(TenantHeader, out var values) ? values.Select(Parse).OfType<Guid>() : []];
        foreach (var id in (IEnumerable<Guid>)[.. named, .. headers.WwwAuthenticate.Select(FromChallenge).OfType<Guid>()])
        {
            if (id != Guid.Empty)
            {
                return new EntraTenant(id);
            }
        }

        return named.Length > 0 ? new NoEntraTenant() : new TenantNotSaid();
    }

    // Bearer authorization_uri=https://login.microsoftonline.com/{tenant}: only the id is taken from it, never the address.
    private static Guid? FromChallenge(AuthenticationHeaderValue challenge)
    {
        const string name = "authorization_uri=";
        if (!string.Equals(challenge.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            || challenge.Parameter is not { } parameter
            || parameter.IndexOf(name, StringComparison.OrdinalIgnoreCase) is not (>= 0 and var at))
        {
            return null;
        }

        var address = parameter[(at + name.Length)..].TrimStart('"').Split('"', ',', ' ')[0];
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Segments is [_, var tenant, ..] ? Parse(tenant.TrimEnd('/')) : null;
    }

    private static Guid? Parse(string text) => Guid.TryParseExact(text.Trim(), "D", out var id) ? id : null;
}
