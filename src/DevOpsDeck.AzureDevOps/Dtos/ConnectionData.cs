using System.Text.Json.Serialization;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>The answer of <c>_apis/connectionData</c>: who the token belongs to.</summary>
/// <param name="AuthenticatedUser">The identity the token authenticates.</param>
/// <param name="AuthorizedUser">The identity requests run as (the same unless impersonating).</param>
/// <param name="InstanceId">The organisation's id.</param>
/// <param name="DeploymentId">The deployment's id.</param>
/// <param name="DeploymentType">For example <c>hosted</c>.</param>
public sealed record ConnectionData(
    ConnectionIdentity AuthenticatedUser,
    ConnectionIdentity? AuthorizedUser,
    Guid InstanceId,
    Guid DeploymentId,
    string? DeploymentType);

/// <summary>An identity as <c>connectionData</c> returns it (a different shape from <see cref="IdentityRef"/>).</summary>
/// <param name="Id">The identity id.</param>
/// <param name="Descriptor">The legacy identity descriptor.</param>
/// <param name="SubjectDescriptor">The subject descriptor (<c>aad.…</c>).</param>
/// <param name="ProviderDisplayName">The display name from the identity provider.</param>
/// <param name="CustomDisplayName">A display name the user set, if any; wins over the provider's.</param>
/// <param name="IsActive">Whether the identity is active.</param>
/// <param name="Properties">The few properties read from the property bag.</param>
public sealed record ConnectionIdentity(
    Guid Id,
    string? Descriptor,
    string? SubjectDescriptor,
    string? ProviderDisplayName,
    string? CustomDisplayName,
    bool IsActive,
    ConnectionIdentityProperties? Properties) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized() => IdentitiesSeen.Report(Id == Guid.Empty ? null : Id.ToString("D"), SubjectDescriptor, UniqueName, false);

    /// <summary>The name to show: the custom display name if set, else the provider's.</summary>
    [JsonIgnore]
    public string? DisplayName => string.IsNullOrWhiteSpace(CustomDisplayName) ? ProviderDisplayName : CustomDisplayName;

    /// <summary>The sign-in name (the <c>Account</c> property), usually an e-mail address.</summary>
    [JsonIgnore]
    public string? UniqueName => Properties?.Account?.Value;
}

/// <summary>The properties of a <see cref="ConnectionIdentity"/> that the app reads; the rest are ignored.</summary>
/// <param name="Account">The sign-in name.</param>
public sealed record ConnectionIdentityProperties(ConnectionIdentityProperty? Account);

/// <summary>One entry of the identity property bag: <c>{ "$type": "System.String", "$value": "…" }</c>.</summary>
/// <param name="Value">The <c>$value</c>.</param>
public sealed record ConnectionIdentityProperty([property: JsonPropertyName("$value")] string? Value);
