using System.Text.Json;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.Phone.Requests;

/// <summary>A body of JSON.</summary>
/// <param name="Is">Whether it says this and nothing more.</param>
public sealed record JsonBody(Func<JsonElement, bool> Is);

/// <summary>
/// A body that is one image as <see cref="ImageMetadata.Remove"/> leaves it: with a place or a camera in it, it does not go. Its
/// name is <see cref="PhoneWrites.ImageName"/> in the query, or the end of the path, and ends as what it is.
/// </summary>
/// <param name="IsNameInPath">
/// The name is its address (<see cref="ImageAddress.NewFileName"/>): without the twelve characters no other has it could take the place of a file that is there, and does not go.
/// </param>
public sealed record ImageBody(bool IsNameInPath = false);

/// <summary>No body at all.</summary>
public sealed record NoBody;

/// <summary>What the body of a write is.</summary>
public union PhoneWriteBody(JsonBody, ImageBody, NoBody);

/// <summary>One write the phone app can send.</summary>
/// <param name="Request">The client method that sends it, its method and its path. Where that begins with a name, it is the connected project's.</param>
/// <param name="Query">The whole query, without its question mark: nothing in it is variable but an image's name.</param>
/// <param name="MediaType">What its body says it is; null with none.</param>
/// <param name="Body">What its body may be.</param>
public sealed record PhoneWrite(PhoneRequest Request, string Query, string? MediaType, PhoneWriteBody Body);

/// <summary>
/// Every write the phone app can send, apart from the reads (<see cref="PhoneRequests"/>). A line here lets nothing out by
/// itself: <see cref="RequestGuard"/> sends a write only when it is one of these and <see cref="Writing.SendStep"/> has just
/// allowed exactly that request (<see cref="WritePermit"/>).
/// </summary>
public static partial class PhoneWrites
{
    /// <summary>Where the name of an image stands in the query of its upload.</summary>
    public const string ImageName = "{image}";

    /// <summary>What a like is for.</summary>
    internal const string LikeFor = "a like of a comment on a pull request";

    /// <summary>What taking it back is for.</summary>
    internal const string UnlikeFor = "the end of the person's own like";

    /// <summary>What a reaction is for.</summary>
    internal const string ReactFor = "a reaction to a comment on a work item";

    /// <summary>What taking it back is for.</summary>
    internal const string UnreactFor = "the end of the person's own reaction";

    /// <summary>What a vote is for.</summary>
    internal const string VoteFor = "the person's own vote on a pull request";

    /// <summary>What setting auto-complete is for.</summary>
    internal const string SetAutoCompleteFor = "auto-complete on a pull request, as the person";

    /// <summary>What cancelling it is for.</summary>
    internal const string CancelAutoCompleteFor = "the end of auto-complete on a pull request";

    /// <summary>What publishing is for.</summary>
    internal const string PublishFor = "the end of a draft, which publishes it";

    /// <summary>What changing a description is for.</summary>
    internal const string DescriptionFor = "the description of a pull request, and nothing else of it";

    /// <summary>What an image of a pull request is for.</summary>
    internal const string PullRequestImageFor = "an image for a comment on a pull request or its description";

    /// <summary>What a run of the profile's deploy or redeploy pipeline is for.</summary>
    internal const string RunFor = "a run that deploys what the person chose, through the team profile's own pipeline";

    /// <summary>What its dry run is for.</summary>
    internal const string CheckRunFor = "the check of such a run, which starts nothing";

    /// <summary>What a stage that runs again is for.</summary>
    internal const string RollBackFor = "a deploy stage of the team profile once more, on the earlier run the person chose";

    /// <summary>What a new tag is for.</summary>
    internal const string TagFor = "one new tag of a version, on the commit the person was shown, in the team profile's repository";

    /// <summary>What there is only while Start deployments is on in Settings. Each is of the team profile only (<see cref="ProfileRuns"/>).</summary>
    internal static IReadOnlyList<string> NeedStartDeployments { get; } = [CheckRunFor, RunFor, RollBackFor, TagFor];

    /// <summary>What there is only while Change pull requests is on in Settings.</summary>
    internal static IReadOnlyList<string> NeedChangePullRequests { get; } = [VoteFor, SetAutoCompleteFor, CancelAutoCompleteFor, PublishFor, DescriptionFor, PullRequestImageFor];

    public static IReadOnlyList<PhoneWrite> All { get; } =
    [
        new(new("WorkItemsClient.AddCommentAsync", "POST", "{name}/_apis/wit/workItems/{n}/comments", "a comment on a work item"),
            "format=markdown&api-version=7.2-preview.4", "application/json", new JsonBody(IsWorkItemComment)),
        new(new("GitClient.CreateThreadAsync", "POST", "{name}/_apis/git/repositories/{id}/pullRequests/{n}/threads", "a comment on a pull request itself"),
            "api-version=7.1", "application/json", new JsonBody(IsPullRequestComment)),

        // An own comment. Neither takes a version: the app reads the comment right before, and sends nothing over another text.
        new(new("WorkItemsClient.UpdateCommentAsync", "PATCH", "{name}/_apis/wit/workItems/{n}/comments/{n}", "the text of an own comment on a work item"),
            "format=markdown&api-version=7.2-preview.4", "application/json", new JsonBody(IsWorkItemComment)),
        new(new("GitClient.UpdateCommentAsync", "PATCH", "{name}/_apis/git/repositories/{id}/pullRequests/{n}/threads/{n}/comments/{n}", "the text of an own comment on a pull request"),
            "api-version=7.1", "application/json", new JsonBody(IsCommentText)),

        // Neither says anything: what is liked is the address, and by whom is the token.
        new(new("GitClient.LikeCommentAsync", "POST", "{name}/_apis/git/repositories/{id}/pullRequests/{n}/threads/{n}/comments/{n}/likes", LikeFor),
            "api-version=7.1", null, new NoBody()),
        new(new("GitClient.UnlikeCommentAsync", "DELETE", "{name}/_apis/git/repositories/{id}/pullRequests/{n}/threads/{n}/comments/{n}/likes", UnlikeFor),
            "api-version=7.1", null, new NoBody()),

        // Neither says anything: the reaction is the end of the address, one of the six, and by whom is the token.
        new(new("WorkItemsClient.AddCommentReactionAsync", "PUT", "{name}/_apis/wit/workItems/{n}/comments/{n}/reactions/{reaction}", ReactFor),
            "api-version=7.1-preview.1", null, new NoBody()),
        new(new("WorkItemsClient.RemoveCommentReactionAsync", "DELETE", "{name}/_apis/wit/workItems/{n}/comments/{n}/reactions/{reaction}", UnreactFor),
            "api-version=7.1-preview.1", null, new NoBody()),

        // No project is in its address: the client reads which one the work item is in, and sends nothing to another's.
        new(new("WorkItemsClient.UpdateAsync", "PATCH", "_apis/wit/workitems/{n}", "a work item's state, and nothing else of it"),
            "api-version=7.1", AdoHttp.JsonPatchMediaType, new JsonBody(IsStateChange)),

        // The same address, told apart by its query and its body: each takes only its own fields.
        new(new("WorkItemsClient.EditAsync", "PATCH", "_apis/wit/workitems/{n}", "one long text of a work item that is Markdown already"),
            "$expand=all&api-version=7.2-preview.3", AdoHttp.JsonPatchMediaType, new JsonBody(IsLongTextChange)),
        new(new("ApprovalsClient.UpdateAsync", "PATCH", "{name}/_apis/pipelines/approvals", "the answer to one approval that waits for the person"),
            "api-version=7.1", "application/json", new JsonBody(IsAnswer)),
        new(new("WorkItemsClient.UploadAttachmentAsync", "POST", "{name}/_apis/wit/attachments", "an image for a comment or a long text of a work item"),
            $"fileName={ImageName}&api-version=7.1", AdoHttp.BytesMediaType, new ImageBody()),

        // Only while Change pull requests is on in Settings. Azure DevOps takes no version with it: the app reads the pull request right before.
        new(new("GitClient.SetVoteAsync", "PUT", "{name}/_apis/git/repositories/{id}/pullRequests/{n}/reviewers/{id}", VoteFor),
            "api-version=7.1", "application/json", new JsonBody(IsVote)),

        // One address, told apart by the body: everything else that can be changed of a pull request goes there too, and is none of these.
        new(new("GitClient.SetAutoCompleteAsync", "PATCH", "{name}/_apis/git/repositories/{id}/pullRequests/{n}", SetAutoCompleteFor),
            "api-version=7.1", "application/json", new JsonBody(IsAutoCompleteSet)),
        new(new("GitClient.CancelAutoCompleteAsync", "PATCH", "{name}/_apis/git/repositories/{id}/pullRequests/{n}", CancelAutoCompleteFor),
            "api-version=7.1", "application/json", new JsonBody(IsAutoCompleteCancelled)),
        new(new("GitClient.SetDraftAsync", "PATCH", "{name}/_apis/git/repositories/{id}/pullRequests/{n}", PublishFor),
            "api-version=7.1", "application/json", new JsonBody(IsPublished)),
        new(new("GitClient.UpdateDescriptionAsync", "PATCH", "{name}/_apis/git/repositories/{id}/pullRequests/{n}", DescriptionFor),
            "api-version=7.1", "application/json", new JsonBody(IsDescription)),
        new(new("GitClient.UploadAttachmentAsync", "POST", "{name}/_apis/git/repositories/{id}/pullRequests/{n}/attachments/{name}", PullRequestImageFor),
            "api-version=7.1", AdoHttp.BytesMediaType, new ImageBody(IsNameInPath: true)),

        // Only while Start deployments is on in Settings. One address, told apart by the body: the first always says that it only checks.
        // Which pipeline, and which of these bodies, is the team profile's to say (ProfileRuns).
        new(new("PipelinesClient.PreviewRunAsync", "POST", "{name}/_apis/pipelines/{n}/runs", CheckRunFor),
            "api-version=7.1", "application/json", new JsonBody(IsRunChecked)),
        new(new("PipelinesClient.RunAsync", "POST", "{name}/_apis/pipelines/{n}/runs", RunFor),
            "api-version=7.1", "application/json", new JsonBody(IsRun)),

        // The same switch. Which stage may is the profile's to say too; which run, the permit's.
        new(new("BuildClient.RetryStageAsync", "PATCH", "{name}/_apis/build/builds/{n}/stages/{stage}", RollBackFor),
            "api-version=7.1", "application/json", new JsonBody(IsStageAgain)),

        // The same switch. The address creates, moves and deletes every kind of ref: what it does is the body's to say, so that is all of it.
        new(new("GitClient.CreateTagAsync", "POST", "{name}/_apis/git/repositories/{name}/refs", TagFor),
            "api-version=7.1", "application/json", new JsonBody(IsNewTag)),
    ];

    /// <summary>The write in <see cref="All"/> that this is, or null.</summary>
    /// <param name="organisation">The connected organisation.</param>
    /// <param name="project">The connected project, the only one that is written to; null while none is chosen: no write.</param>
    /// <param name="method">The request's method.</param>
    /// <param name="uri">Where it goes.</param>
    /// <param name="body">What it says.</param>
    public static PhoneWrite? Find(AdoOrganization organisation, string? project, string method, Uri uri, ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(organisation);
        ArgumentNullException.ThrowIfNull(uri);
        if (project is null || !organisation.Owns(uri))
        {
            return null;
        }

        var path = uri.AbsolutePath[organisation.BaseUri.AbsolutePath.Length..];
        var query = uri.Query.TrimStart('?');
        foreach (var write in All)
        {
            if (write.Request.Matches(method, path) && IsQuery(write, query) && IsIn(write, path, project) && write.Body switch
            {
                JsonBody json => IsJson(json, body),
                ImageBody image => IsImage(image.IsNameInPath ? ImageNameAtEnd(path) : ImageNameIn(query), body),
                NoBody => body.IsEmpty,
            })
            {
                return write;
            }
        }

        return null;
    }

    // One with a project in its address goes to the connected one only.
    private static bool IsIn(PhoneWrite write, string path, string project) =>
        !write.Request.Path.StartsWith("{name}/", StringComparison.Ordinal)
        || string.Equals(Uri.UnescapeDataString(path.Split('/')[0]), project, StringComparison.OrdinalIgnoreCase);

    private static bool IsQuery(PhoneWrite write, string query) => write.Body switch
    {
        JsonBody or NoBody or ImageBody { IsNameInPath: true } => string.Equals(write.Query, query, StringComparison.Ordinal),
        ImageBody => ImageNameIn(query) is { } name && string.Equals(write.Query.Replace(ImageName, name, StringComparison.Ordinal), query, StringComparison.Ordinal),
    };

    // As PrepareImage names one: nothing in it is escaped, or means anything in an address or a text.
    private static string? ImageNameIn(string query) => NamedImage().Match(query) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex(@"\AfileName=([A-Za-z0-9_-]{1,64}\.(?:png|jpg|gif|webp))&", RegexOptions.CultureInvariant)]
    private static partial Regex NamedImage();

    private static string? ImageNameAtEnd(string path) => path[(path.LastIndexOf('/') + 1)..] is var name && NewImage().IsMatch(name) ? name : null;

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,64}-[0-9a-f]{12}\.(?:png|jpg|gif|webp)\z", RegexOptions.CultureInvariant)]
    private static partial Regex NewImage();

    // Asked of the bytes that go, whatever was done to them before: one of the formats, and nothing in it about itself.
    private static bool IsImage(string? name, ReadOnlySpan<byte> body) =>
        body.Length <= PrepareImage.MaxBytes
        && ImageFormats.Detect(body) is { } format
        && name?.EndsWith(ImageFormats.ExtensionOf(format), StringComparison.Ordinal) == true
        && ImageMetadata.Remove(body, format) is { } clean
        && body.SequenceEqual(clean);

    private static bool IsJson(JsonBody wanted, ReadOnlySpan<byte> body)
    {
        try
        {
            var reader = new Utf8JsonReader(body);
            using var json = JsonDocument.ParseValue(ref reader);
            return reader.BytesConsumed == body.Length && wanted.Is(json.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsWorkItemComment(JsonElement body) => Has(body, "text") && IsText(body.GetProperty("text"));

    // One comment, of text, as a new thread that is open. Another property would be a file, a line or an answer to somebody.
    private static bool IsPullRequestComment(JsonElement body) =>
        Has(body, "comments", "status")
        && IsNumber(body.GetProperty("status"), 1)
        && body.GetProperty("comments") is { ValueKind: JsonValueKind.Array } comments
        && comments.GetArrayLength() == 1
        && Has(comments[0], "parentCommentId", "content", "commentType")
        && IsNumber(comments[0].GetProperty("parentCommentId"), 0)
        && IsNumber(comments[0].GetProperty("commentType"), 1)
        && IsText(comments[0].GetProperty("content"));

    // The text and nothing beside it: another property would be a like, a type or a deletion.
    private static bool IsCommentText(JsonElement body) => Has(body, "content") && IsText(body.GetProperty("content"));

    // Two operations: the revision that was shown is still the one there is, and the state. Another one would be another field.
    private static bool IsStateChange(JsonElement body) =>
        body.ValueKind == JsonValueKind.Array
        && body.GetArrayLength() == 2
        && IsRevisionTest(body[0])
        && IsOperation(body[1], "add", $"/fields/{WorkItem.StateField}")
        && IsText(body[1].GetProperty("value"));

    // Three operations: the revision that was read, one of the long texts, and that this very text is Markdown. Never emptied, and
    // never another form: Azure DevOps takes no HTML back.
    private static bool IsLongTextChange(JsonElement body) =>
        body.ValueKind == JsonValueKind.Array
        && body.GetArrayLength() == 3
        && IsRevisionTest(body[0])
        && WorkItemLongText.Fields.Any(f => IsOperation(body[1], "add", $"/fields/{f.Field}") && IsOperation(body[2], "add", $"/multilineFieldsFormat/{f.Field}"))
        && IsText(body[1].GetProperty("value"))
        && body[2].GetProperty("value") is { ValueKind: JsonValueKind.String } format
        && format.ValueEquals("Markdown");

    private static bool IsRevisionTest(JsonElement operation) =>
        IsOperation(operation, "test", "/rev")
        && operation.GetProperty("value") is { ValueKind: JsonValueKind.Number } revision
        && revision.TryGetInt32(out var number)
        && number > 0;

    // One approval, approved or rejected. Azure DevOps takes several in one request, and has a property that gives an approval to
    // somebody else: neither ever leaves the phone. That it is the one that was shown is the permit's to say.
    private static bool IsAnswer(JsonElement body) =>
        body.ValueKind == JsonValueKind.Array
        && body.GetArrayLength() == 1
        && (Has(body[0], "approvalId", "status") || Has(body[0], "approvalId", "status", "comment") && IsText(body[0].GetProperty("comment")))
        && body[0].GetProperty("approvalId") is { ValueKind: JsonValueKind.String } id
        && Guid.TryParseExact(id.GetString(), "D", out var approval)
        && approval != Guid.Empty
        && body[0].GetProperty("status") is { ValueKind: JsonValueKind.String } status
        && (status.ValueEquals("approved") || status.ValueEquals("rejected"));

    // One of the five votes and nothing beside it: another property would be a flag, a decline or a required reviewer.
    private static bool IsVote(JsonElement body) =>
        Has(body, "vote") && Enum.GetValues<PullRequestVote>().Any(v => IsNumber(body.GetProperty("vote"), (int)v));

    // Who sets it, and how it is completed: each of the options once, of its own kind, and none but these. Another one, or another property
    // beside them, would complete it now, pass over its policies, or change its branch, its text or its state.
    private static bool IsAutoCompleteSet(JsonElement body) =>
        Has(body, "autoCompleteSetBy", "completionOptions")
        && IdOf(body.GetProperty("autoCompleteSetBy")) is { } setter
        && setter != Guid.Empty
        && body.GetProperty("completionOptions") is { ValueKind: JsonValueKind.Object } options
        && options.EnumerateObject().Select(o => o.Name).ToList() is var names
        && names.Contains("mergeStrategy")
        && names.Distinct(StringComparer.Ordinal).Count() == names.Count
        && options.EnumerateObject().All(o => o.Name switch
        {
            "mergeStrategy" => o.Value.ValueKind == JsonValueKind.String && (o.Value.ValueEquals("noFastForward") || o.Value.ValueEquals("squash") || o.Value.ValueEquals("rebase") || o.Value.ValueEquals("rebaseMerge")),
            "deleteSourceBranch" or "transitionWorkItems" or "squashMerge" => o.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "mergeCommitMessage" => o.Value.ValueKind == JsonValueKind.String,
            "autoCompleteIgnoreConfigIds" => o.Value.ValueKind == JsonValueKind.Array && o.Value.EnumerateArray().All(i => i.ValueKind == JsonValueKind.Number && i.TryGetInt32(out var id) && id > 0),
            _ => false,
        });

    // Nobody sets it, and nothing beside that.
    private static bool IsAutoCompleteCancelled(JsonElement body) => Has(body, "autoCompleteSetBy") && IdOf(body.GetProperty("autoCompleteSetBy")) == Guid.Empty;

    // No draft any more, and nothing beside that. Never the other way: making one a draft takes every vote away.
    private static bool IsPublished(JsonElement body) => Has(body, "isDraft") && body.GetProperty("isDraft").ValueKind == JsonValueKind.False;

    // The text and nothing beside it, never emptied, and never longer than Azure DevOps takes: a cut text would be somebody's loss.
    private static bool IsDescription(JsonElement body) =>
        Has(body, "description") && IsText(body.GetProperty("description")) && body.GetProperty("description").GetString()!.Length <= EditRules.MaxDescription;

    private static bool IsRunChecked(JsonElement body) =>
        (Has(body, "previewRun", "resources") || Has(body, "previewRun", "resources", "templateParameters"))
        && body.GetProperty("previewRun").ValueKind == JsonValueKind.True
        && RunsAtOneRef(body);

    // Without the word that it only checks, whatever its value: one that says "false" is not what the app sends either.
    private static bool IsRun(JsonElement body) => (Has(body, "resources") || Has(body, "resources", "templateParameters")) && RunsAtOneRef(body);

    // One ref that is not there, a tag, on a commit. An old id that is one would move a ref, a new one of zeros would delete it, and a second
    // entry would be another ref.
    private static bool IsNewTag(JsonElement body) =>
        body.ValueKind == JsonValueKind.Array
        && body.GetArrayLength() == 1
        && Has(body[0], "name", "oldObjectId", "newObjectId")
        && IsText(body[0].GetProperty("name"))
        && body[0].GetProperty("name").GetString() is { } name
        && name.StartsWith(GitRefs.TagsPrefix, StringComparison.Ordinal)
        && GitTagNames.Problem(name[GitRefs.TagsPrefix.Length..]) is null
        && body[0].GetProperty("oldObjectId") is { ValueKind: JsonValueKind.String } old
        && old.ValueEquals(GitClient.NoObject)
        && body[0].GetProperty("newObjectId") is { ValueKind: JsonValueKind.String } made
        && GitClient.IsObjectId(made.GetString())
        && !made.ValueEquals(GitClient.NoObject);

    // Every job of the stage, and not the stages before it. Another state would cancel it.
    private static bool IsStageAgain(JsonElement body) =>
        Has(body, "state", "forceRetryAllJobs", "retryDependencies")
        && body.GetProperty("state") is { ValueKind: JsonValueKind.String } state
        && state.ValueEquals("retry")
        && body.GetProperty("forceRetryAllJobs").ValueKind == JsonValueKind.True
        && body.GetProperty("retryDependencies").ValueKind == JsonValueKind.False;

    // The pipeline's own repository at a tag, or at a branch, and parameters of text. A branch may name its commit, a tag may not. Another
    // property would be a variable, a stage to skip or a pipeline's own text in place of the one in the repository.
    private static bool RunsAtOneRef(JsonElement body) =>
        Has(body.GetProperty("resources"), "repositories")
        && body.GetProperty("resources").GetProperty("repositories") is var repositories
        && Has(repositories, PipelinesClient.SelfRepository)
        && repositories.GetProperty(PipelinesClient.SelfRepository) is var self
        && (Has(self, "refName") || Has(self, "refName", "version") && IsCommit(self.GetProperty("version")))
        && self.GetProperty("refName") is { ValueKind: JsonValueKind.String } at
        && at.GetString() is { } name
        && (name.StartsWith(GitRefs.TagsPrefix, StringComparison.Ordinal) && !self.TryGetProperty("version", out _) || GitRefs.IsBranch(name) && BranchPatterns.IsBranchName(GitRefs.Branch(name)))
        && (!body.TryGetProperty("templateParameters", out var parameters) || AreTexts(parameters));

    // A whole commit id as the app writes one, in small letters, and one that can be a commit: a short one could come to mean another.
    private static bool IsCommit(JsonElement version) =>
        version.ValueKind == JsonValueKind.String
        && version.GetString() is { } id
        && GitClient.IsObjectId(id)
        && !id.Any(char.IsAsciiLetterUpper)
        && id != GitClient.NoObject;

    // Each name once: of two values for one the server alone would know which counts.
    private static bool AreTexts(JsonElement parameters) =>
        parameters.ValueKind == JsonValueKind.Object
        && parameters.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.String)
        && parameters.EnumerateObject().Select(p => p.Name).ToList() is var names
        && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Count;

    private static Guid? IdOf(JsonElement person) =>
        Has(person, "id") && person.GetProperty("id") is { ValueKind: JsonValueKind.String } id && Guid.TryParseExact(id.GetString(), "D", out var read) ? read : null;

    private static bool IsOperation(JsonElement operation, string op, string path) =>
        Has(operation, "op", "path", "value") && operation.GetProperty("op").ValueEquals(op) && operation.GetProperty("path").ValueEquals(path);

    // These properties, each once, and no other.
    private static bool Has(JsonElement value, params string[] names) =>
        value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal));

    private static bool IsText(JsonElement value) => value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString());

    private static bool IsNumber(JsonElement value, int wanted) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number == wanted;
}
