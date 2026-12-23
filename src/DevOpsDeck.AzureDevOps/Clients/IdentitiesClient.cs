using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>A person or group read by id: its id, the name to show, its subject descriptor and whether it is a group.</summary>
public sealed record IdentityName(Guid Id, string Name, string? SubjectDescriptor, bool IsGroup);

/// <summary>
/// Reads people by id through Microsoft's documented Identities - Read Identities on the identity service
/// (<see cref="AdoOrganization.IdentitiesUri"/>, read by <see cref="AdoHttp.GetIdentitiesAsync{T}"/>): the second
/// exception to the rule that the credential goes only to the organisation's own host, so that a person mentioned in a
/// pull request shows by name. Nothing else may use it.
/// </summary>
public sealed class IdentitiesClient(AdoHttp http)
{
    /// <summary>
    /// The largest answer read. An identity with its properties is about 2 KB in Microsoft Learn's samples; 50 of them
    /// are about 100 KB, so 1 MB leaves room without reading anything unbounded.
    /// </summary>
    public const long MaxResponseBytes = 1024 * 1024;

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// The identities among <paramref name="ids"/> (1 to <see cref="AdoOrganization.MaxIdentityIds"/>, different, none
    /// empty) that Azure DevOps returns, named by their custom display name when set, else the provider's. An identity
    /// whose id does not parse, is not one asked for, or has no name is left out; an id not returned is simply absent.
    /// Throws <see cref="AdoApiException"/> on any failure (an error status, a redirect, an HTML page, an answer over
    /// <see cref="MaxResponseBytes"/>, JSON that does not fit).
    /// </summary>
    public async Task<IReadOnlyList<IdentityName>> ReadAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
    {
        var uri = _http.Organization.IdentitiesUri(ids);
        var answer = await _http.GetIdentitiesAsync(uri, AdoJsonContext.Default.AdoListIdentityRead, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        var asked = ids.ToHashSet();
        var found = new List<IdentityName>();
        foreach (var identity in answer.Value ?? [])
        {
            var name = !string.IsNullOrWhiteSpace(identity.CustomDisplayName) ? identity.CustomDisplayName : identity.ProviderDisplayName;
            if (Guid.TryParse(identity.Id, out var id) && asked.Remove(id) && !string.IsNullOrWhiteSpace(name))
            {
                var descriptor = string.IsNullOrWhiteSpace(identity.SubjectDescriptor) ? null : identity.SubjectDescriptor.Trim();
                found.Add(new IdentityName(id, name.Trim(), descriptor, identity.IsContainer == true));
            }
        }

        return found;
    }
}
