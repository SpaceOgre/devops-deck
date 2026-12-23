using System.Text.Json.Serialization;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// A person or group as Azure DevOps embeds it in other objects (assigned to, created by, reviewers).
/// </summary>
/// <param name="Id">The identity id, a GUID as text (kept as text: some payloads send an empty id for "unassigned").</param>
/// <param name="DisplayName">The name to show.</param>
/// <param name="UniqueName">The sign-in name, usually an e-mail address.</param>
/// <param name="ImageUrl">The avatar URL; needs the same credentials as the API.</param>
/// <param name="Descriptor">The subject descriptor (<c>aad.…</c>), the stable id in Graph APIs.</param>
public sealed record IdentityRef(
    string? Id,
    string? DisplayName,
    string? UniqueName,
    string? ImageUrl,
    string? Descriptor) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized() => IdentitiesSeen.Report(Id, Descriptor, UniqueName, IsContainer == true);

    /// <summary>Whether it is a group (documented as deprecated, but still sent); null when left out.</summary>
    public bool? IsContainer { get; init; }
}
