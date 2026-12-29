using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>What is said when a tag was not created, in every app that creates one.</summary>
public static class TagWords
{
    /// <summary>For a person who may not create tags: no scope of a token changes that.</summary>
    public const string Permission =
        "You may not create tags in this repository: it needs the permission \"Create tag\", which an administrator of the repository gives. Another token does not help.";

    /// <summary>Whether a refusal is about the person's permission on the repository, which no scope of the token changes.</summary>
    public static bool IsPermission(AdoApiException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.TypeKey?.Contains("NeedsPermission", StringComparison.OrdinalIgnoreCase) == true
            || error.ServerMessage?.Contains("TF401027", StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>What is said of a name that is taken.</summary>
    public static string Exists(RepositoryTag there, string? by = null)
    {
        ArgumentNullException.ThrowIfNull(there);
        return $"{there.Name} exists already, on {TagCommit.Shorten(there.CommitId)}{by}. Nothing was created or changed.";
    }

    /// <summary>What Refs - Update says of a tag it did not create: it answers 200 all the same.</summary>
    public static string Of(GitRefUpdateStatus? status) => status switch
    {
        GitRefUpdateStatus.CreateTagPermissionRequired or GitRefUpdateStatus.WritePermissionRequired => Permission,
        GitRefUpdateStatus.StaleOldObjectId or GitRefUpdateStatus.ForcePushRequired => "A tag with that name exists already.",
        GitRefUpdateStatus.InvalidRefName => "Azure DevOps does not take that name.",
        GitRefUpdateStatus.RefNameConflict => "The name is in conflict with another one: a tag cannot be named as the folder of others, and capitals may not be all that differs.",
        GitRefUpdateStatus.UnresolvableToCommit => "The commit was not found.",
        GitRefUpdateStatus.Locked => "The name is locked.",
        GitRefUpdateStatus.RejectedByPlugin or GitRefUpdateStatus.RejectedByPolicy => "A rule of the repository or the organisation refused it.",
        _ => "Azure DevOps did not say why.",
    };
}
