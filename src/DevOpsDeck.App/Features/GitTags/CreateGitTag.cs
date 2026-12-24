using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>A tag to create.</summary>
/// <param name="Name">Its name, without <c>refs/tags/</c>.</param>
/// <param name="CommitId">The commit it is put on.</param>
/// <param name="Message">Its message; empty for a tag without one.</param>
public sealed record NewTag(string Name, string CommitId, string Message)
{
    /// <summary>The most characters a message may have here: the app's own limit, Azure DevOps names none.</summary>
    public const int MaxMessage = 4000;

    /// <summary>A message as it is sent: lines end with \n, whatever the box or a paste used.</summary>
    public static string Clean(string message) =>
        (message ?? throw new ArgumentNullException(nameof(message))).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    public bool HasMessage => Message.Length > 0;
}

/// <summary>What became of a tag, in words.</summary>
public closed record TagOutcome(string Text)
{
    /// <summary>It is there, on the chosen commit.</summary>
    public sealed record Created(string Text) : TagOutcome(Text);

    /// <summary>It was refused, and nothing was created. <paramref name="Error"/> is null when the answer was not an error.</summary>
    public sealed record Refused(string Text, AdoApiException? Error = null) : TagOutcome(Text);

    /// <summary>A tag with a message was refused, most likely for the token's scope: one without may be allowed.</summary>
    public sealed record MessageRefused(string Text, AdoApiException Error) : TagOutcome(Text);

    /// <summary>Something else is there, or it is not known what is. <paramref name="Error"/> is null when no error came.</summary>
    public sealed record Unsure(string Text, AdoApiException? Error = null) : TagOutcome(Text);
}

/// <summary>
/// Creates a tag: one request, never sent a second time, then the tag is read to say what is there. It never moves, replaces
/// or deletes one: the client has no call for it.
/// </summary>
public static class CreateGitTag
{
    /// <summary>The write's name without a message: Code (Read &amp; write).</summary>
    public const string ScopeKey = "create-git-tag";

    /// <summary>Its name with one, which needs a wider scope of its own.</summary>
    public const string MessageScopeKey = "create-git-tag-message";

    /// <summary>The request that is sent.</summary>
    public static WriteRequest Request(ActiveConnection connection, string repository, NewTag tag)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tag);
        return tag.HasMessage
            ? WriteRequest.Json(
                connection.Http,
                "POST",
                GitClient.AnnotatedTagsPath(connection.Project, repository),
                GitClient.AnnotatedTagBody(tag.Name, tag.CommitId, tag.Message),
                AdoJsonContext.Default.GitAnnotatedTagCreate)
            : WriteRequest.Json(
                connection.Http,
                "POST",
                GitClient.RefsPath(connection.Project, repository),
                GitClient.TagBody(tag.Name, tag.CommitId),
                AdoJsonContext.Default.IReadOnlyListGitRefUpdate);
    }

    /// <summary>Sends it once and reads what is there. Never throws for what Azure DevOps answers.</summary>
    public static async Task<TagOutcome> SendAsync(TagReads reads, NewTag tag, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(tag);
        var connection = reads.Connection;
        try
        {
            if (tag.HasMessage)
            {
                await connection.Git.CreateAnnotatedTagAsync(connection.Project, reads.Repository, tag.Name, tag.CommitId, tag.Message, cancellationToken);
            }
            else if (await connection.Git.CreateTagAsync(connection.Project, reads.Repository, tag.Name, tag.CommitId, cancellationToken) is { Success: not true } refused)
            {
                return await RefusedAsync(reads, tag, new TagOutcome.Refused($"{tag.Name} was not created. {Words(refused.UpdateStatus)}"));
            }
        }
        catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
        {
            return await RefusedAsync(reads, tag, OutcomeOf(ex, tag));
        }
        catch (AdoApiException ex)
        {
            return await LookAsync(reads, tag, ex, $"Azure DevOps gave no clear answer ({ex.Message.TrimEnd('.')}).");
        }
        catch (OperationCanceledException)
        {
            return await LookAsync(reads, tag, null, "The answer was not waited for.");
        }

        return await LookAsync(reads, tag, null, null);
    }

    /// <summary>Whether a refusal is about the person's permission on the repository, which no scope of the token changes.</summary>
    public static bool IsPermission(AdoApiException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.TypeKey?.Contains("NeedsPermission", StringComparison.OrdinalIgnoreCase) == true
            || error.ServerMessage?.Contains("TF401027", StringComparison.OrdinalIgnoreCase) == true;
    }

    private const string PermissionText =
        "You may not create tags in this repository: it needs the permission \"Create tag\", which an administrator of the repository gives. Another token does not help.";

    private static TagOutcome OutcomeOf(AdoApiException error, NewTag tag)
    {
        if (IsPermission(error))
        {
            // Without the error: it says nothing about the token's scope.
            return new TagOutcome.Refused($"{tag.Name} was not created. {PermissionText}");
        }

        // A 401 too: the dialog read with this token right before, so it is accepted, and only the scope is left.
        if (tag.HasMessage && error.Kind is (AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized))
        {
            return new TagOutcome.MessageRefused(
                $"{tag.Name} was not created. Azure DevOps refused a tag with a message and did not say why: most likely the token lacks the scope {TokenScopes.TagMessages.Label}. Without the message {TokenScopes.Code.Label} is enough.",
                error);
        }

        return new TagOutcome.Refused($"{tag.Name} was not created. {error.Message}", error);
    }

    // A refusal does not always say why; that the name was taken meanwhile is seen by looking.
    private static async Task<TagOutcome> RefusedAsync(TagReads reads, NewTag tag, TagOutcome refusal)
    {
        try
        {
            return await reads.CreatedAsync(tag.Name, CancellationToken.None) is { } there
                ? new TagOutcome.Refused(ExistsText(there))
                : refusal;
        }
        catch (AdoApiException)
        {
            return refusal;
        }
    }

    // problem: why the answer does not say; null when it said that the tag was created.
    private static async Task<TagOutcome> LookAsync(TagReads reads, NewTag tag, AdoApiException? error, string? problem)
    {
        RepositoryTag? there;
        try
        {
            there = await reads.CreatedAsync(tag.Name, CancellationToken.None);
        }
        catch (AdoApiException ex)
        {
            return problem is null
                ? new TagOutcome.Created($"Created {tag.Name}. It could not be read again to check its commit: {ex.Message}")
                : new TagOutcome.Unsure($"{tag.Name} may have been created. {problem} The tags could not be read either: look in Azure DevOps before you try again.", error);
        }

        if (there is null)
        {
            return new TagOutcome.Unsure(
                problem is null
                    ? $"Azure DevOps said that {tag.Name} was created, but it is not among the tags. Look in Azure DevOps before you try again."
                    : $"{tag.Name} is not there. {problem} It was read just now, and nothing was sent again: look once more before you do.",
                error);
        }

        // A tag with a message is a new object: one without is somebody else's, on whatever commit.
        var isOurs = there.CommitId == tag.CommitId && there.IsAnnotated == tag.HasMessage;
        return !isOurs
            ? new TagOutcome.Unsure($"{tag.Name} is there, but on {TagCommit.Shorten(there.CommitId)}{(there.IsAnnotated == tag.HasMessage ? string.Empty : there.IsAnnotated ? " with a message" : " without a message")}: not as you chose. Someone else may have created it. Nothing was changed.", error)
            : new TagOutcome.Created(problem is null
                ? $"Created {tag.Name} on {TagCommit.Shorten(tag.CommitId)}. A tag is removed in the browser."
                : $"{tag.Name} is there, on {TagCommit.Shorten(tag.CommitId)}. {problem} It was read just now. A tag is removed in the browser.");
    }

    /// <summary>What is said of a name that is taken.</summary>
    public static string ExistsText(RepositoryTag there, string? by = null)
    {
        ArgumentNullException.ThrowIfNull(there);
        return $"{there.Name} exists already, on {TagCommit.Shorten(there.CommitId)}{by}. Nothing was created or changed.";
    }

    // What Refs - Update says of a tag it did not create.
    private static string Words(GitRefUpdateStatus? status) => status switch
    {
        GitRefUpdateStatus.CreateTagPermissionRequired or GitRefUpdateStatus.WritePermissionRequired => PermissionText,
        GitRefUpdateStatus.StaleOldObjectId or GitRefUpdateStatus.ForcePushRequired => "A tag with that name exists already.",
        GitRefUpdateStatus.InvalidRefName => "Azure DevOps does not take that name.",
        GitRefUpdateStatus.RefNameConflict => "The name is in conflict with another one: a tag cannot be named as the folder of others, and capitals may not be all that differs.",
        GitRefUpdateStatus.UnresolvableToCommit => "The commit was not found.",
        GitRefUpdateStatus.Locked => "The name is locked.",
        GitRefUpdateStatus.RejectedByPlugin or GitRefUpdateStatus.RejectedByPolicy => "A rule of the repository or the organisation refused it.",
        _ => "Azure DevOps did not say why.",
    };
}
