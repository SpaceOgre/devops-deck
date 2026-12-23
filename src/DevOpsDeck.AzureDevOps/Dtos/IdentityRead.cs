namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// One identity in the answer of Identities - Read Identities (<c>Identity</c> in Microsoft Learn's REST reference, 7.1).
/// Only what a person mention shows is read: the id, the names, the subject descriptor (for the picture) and whether it
/// is a group. <c>descriptor</c> (documented as an <c>IdentityDescriptor</c> object, sent as a string in the samples),
/// <c>properties</c> (mail address, account) and the membership lists are left out on purpose.
/// </summary>
/// <param name="Id">The identity's id ("Storage Key, or VSID"), the GUID a mention carries.</param>
/// <param name="ProviderDisplayName">"The display name for the identity as specified by the source identity provider."</param>
/// <param name="CustomDisplayName">"The custom display name for the identity (if any)": shown when set.</param>
/// <param name="SubjectDescriptor">"Subject descriptor of a Graph entity" (<c>aad.…</c>): what a picture is read by.</param>
/// <param name="IsContainer">"True if the identity is a group."</param>
public sealed record IdentityRead(
    string? Id,
    string? ProviderDisplayName,
    string? CustomDisplayName,
    string? SubjectDescriptor,
    bool? IsContainer);
