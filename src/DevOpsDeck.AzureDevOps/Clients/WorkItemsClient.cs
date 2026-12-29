using System.Globalization;
using System.Text;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Work items: WIQL queries, batch reads, the states of a type, and updates (the <c>wit</c> area).</summary>
/// <param name="http">The connection's requests.</param>
/// <param name="ownProject">
/// The connected project's name. When given, every change of an existing work item first reads which project it is in and
/// sends nothing for another project's: the app's states, team and profile are this project's. Null: no check.
/// </param>
public sealed class WorkItemsClient(AdoHttp http, string? ownProject = null, Guid ownProjectId = default)
{
    /// <summary>The most ids <c>workitemsbatch</c> takes in one call.</summary>
    public const int BatchSize = 200;

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));
    private readonly string? _ownProject = ownProject;

    // The own project's name as Azure DevOps has it now: read at most once, and only when a name does not match.
    private Task<string>? _currentName;

    /// <summary>
    /// Whether <paramref name="answered"/>, a work item's project (answers carry only its name), is the connected one: its
    /// saved name, or the name it has now (it may have been renamed). The current name is read by id
    /// (<c>GET _apis/projects/{id}</c>) the first time a name does not match the saved one. With no own project, any is.
    /// </summary>
    public async Task<bool> IsOwnProjectAsync(string? answered, CancellationToken cancellationToken = default)
    {
        if (_ownProject is null || string.Equals(answered, _ownProject, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (answered is null || ownProjectId == Guid.Empty)
        {
            return false;
        }

        var read = _currentName;
        if (read is null || read.IsFaulted || read.IsCanceled)
        {
            // Shared by everyone who asks, so a caller's cancel ends only its own wait.
            read = _currentName = ReadOwnProjectNameAsync();
        }

        return string.Equals(answered, await read.WaitAsync(cancellationToken).ConfigureAwait(false), StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string> ReadOwnProjectNameAsync() =>
        (await _http.GetAsync($"_apis/projects/{ownProjectId:D}", AdoJsonContext.Default.TeamProjectReference, cancellationToken: CancellationToken.None)
            .ConfigureAwait(false)).Name;

    /// <summary>
    /// Runs a flat WIQL query in <paramref name="project"/> (<c>POST {project}/_apis/wit/wiql</c>) and returns the ids
    /// it matched, in its order.
    /// </summary>
    public Task<IReadOnlyList<int>> QueryIdsAsync(string project, string wiql, CancellationToken cancellationToken = default) =>
        QueryAsync(project, wiql, null, cancellationToken);

    /// <summary>
    /// Runs a flat WIQL query as above, returning at most <paramref name="top"/> ids (<c>$top</c>, Wiql - Query By Wiql).
    /// </summary>
    public Task<IReadOnlyList<int>> QueryIdsAsync(string project, string wiql, int top, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return QueryAsync(project, wiql, new AdoQuery { { "$top", top.ToString(CultureInfo.InvariantCulture) } }, cancellationToken);
    }

    /// <summary>
    /// Lists the work item fields of <paramref name="project"/> (<c>GET {project}/_apis/wit/fields</c>, Fields - List, 7.1:
    /// every field of the organisation the project's process can use, in the <c>{ count, value }</c> envelope, unpaged).
    /// A read only: the profile editor's pick list of fields.
    /// </summary>
    public Task<IReadOnlyList<WorkItemFieldInfo>> ListFieldsAsync(string project, CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{AdoPath.Segment(project)}/_apis/wit/fields",
            AdoJsonContext.Default.AdoListWorkItemFieldInfo,
            cancellationToken: cancellationToken);

    /// <summary>
    /// The tags <paramref name="project"/> has (<c>GET {project}/_apis/wit/tags</c>, Tags - List, 7.1, scope
    /// <c>vso.work</c>; unpaged, the <c>{ count, value }</c> envelope). Work items and pull requests share them.
    /// </summary>
    public Task<IReadOnlyList<WebApiTagDefinition>> ListTagsAsync(string project, CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            TagsPath(project),
            AdoJsonContext.Default.AdoListWebApiTagDefinition,
            cancellationToken: cancellationToken);

    /// <summary>The path of the project's tags.</summary>
    public static string TagsPath(string project) => $"{AdoPath.Segment(project)}/_apis/wit/tags";

    private async Task<IReadOnlyList<int>> QueryAsync(string project, string wiql, AdoQuery? query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wiql);
        var result = await _http.PostAsync(
            WiqlPath(project),
            new WiqlQuery(wiql),
            AdoJsonContext.Default.WiqlQuery,
            AdoJsonContext.Default.WiqlResult,
            query,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return [.. (result.WorkItems ?? []).Select(w => w.Id)];
    }

    /// <summary>
    /// Reads <paramref name="ids"/> with <paramref name="fields"/> (<c>POST _apis/wit/workitemsbatch</c>), in calls of at
    /// most <see cref="BatchSize"/>, one after the other. An id that does not exist or that the user cannot read is left
    /// out (<c>errorPolicy: omit</c>) rather than failing the whole call; so is anything returned that was not asked for.
    /// </summary>
    public async Task<IReadOnlyList<WorkItem>> GetBatchAsync(
        IReadOnlyCollection<int> ids,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(fields);
        var items = new List<WorkItem>(ids.Count);
        foreach (var chunk in ids.Distinct().Chunk(BatchSize))
        {
            var list = await _http.PostAsync(
                BatchPath,
                BatchBody(chunk, fields),
                AdoJsonContext.Default.WorkItemBatchRequest,
                AdoJsonContext.Default.AdoListWorkItem,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var asked = chunk.ToHashSet();
            items.AddRange((list.Value ?? []).Where(w => w is not null && asked.Contains(w.Id)));
        }

        return items;
    }

    /// <summary>
    /// The api-version of the reads that carry each large text field's format (<see cref="WorkItem.MultilineFieldsFormat"/>):
    /// Get Work Items Batch documents <c>multilineFieldsFormat</c> on the work item in 7.2-preview.1.
    /// </summary>
    public const string DetailsApiVersion = "7.2-preview.1";

    /// <summary>
    /// One work item with every field and its links (<c>POST _apis/wit/workitemsbatch</c>, api-version
    /// <see cref="DetailsApiVersion"/>, <c>$expand: all</c> and no fields: the two are not sent together), for the detail
    /// pane of the selected item: its description, acceptance criteria, repro steps and system info with their formats,
    /// and its children (<see cref="WorkItem.ChildIds"/>). Null when Azure DevOps returns no such item (deleted, or not
    /// readable with the token).
    /// </summary>
    public async Task<WorkItem?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
    {
        var list = await _http.PostAsync(
            BatchPath,
            DetailsBody(id),
            AdoJsonContext.Default.WorkItemBatchRequest,
            AdoJsonContext.Default.AdoListWorkItem,
            apiVersion: DetailsApiVersion,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return (list.Value ?? []).FirstOrDefault(w => w is not null && w.Id == id);
    }

    /// <summary>The body of a details read: <c>{ "ids": [id], "errorPolicy": "omit", "$expand": "all" }</c>.</summary>
    public static WorkItemBatchRequest DetailsBody(int id) => new([id], null, "omit") { Expand = "all" };

    /// <summary>The api-version of the comments calls: Comments - Get Comments and Add Work Item Comment are preview only.</summary>
    public const string CommentsApiVersion = "7.2-preview.4";

    /// <summary>The path of a work item's comments: <c>{project}/_apis/wit/workItems/{id}/comments</c>.</summary>
    public static string CommentsPath(string project, int id) =>
        $"{AdoPath.Segment(project)}/_apis/wit/workItems/{id.ToString(CultureInfo.InvariantCulture)}/comments";

    /// <summary>
    /// The newest <paramref name="top"/> comments of work item <paramref name="id"/>, newest first (Comments - Get
    /// Comments: <c>$top</c>, <c>order=desc</c>, <c>$expand=reactions</c>, deleted ones not asked for), one page; <see cref="WorkItemCommentList.TotalCount"/>
    /// says how many there are in all.
    /// </summary>
    public Task<WorkItemCommentList> ListCommentsAsync(string project, int id, int top, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return _http.GetAsync(
            CommentsPath(project, id),
            AdoJsonContext.Default.WorkItemCommentList,
            CommentsQuery(top),
            CommentsApiVersion,
            cancellationToken);
    }

    /// <summary>The query of a comments read: <c>$top</c>, <c>order=desc</c> and <c>$expand=reactions</c>.</summary>
    public static AdoQuery CommentsQuery(int top) => new()
    {
        { "$top", top.ToString(CultureInfo.InvariantCulture) },
        { "order", "desc" },
        { "$expand", "reactions" },
    };

    /// <summary>The api-version of the reaction calls: Comments Reactions - Create and Delete are preview only.</summary>
    public const string ReactionsApiVersion = "7.1-preview.1";

    /// <summary>The path of one kind of reaction of a comment: <c>…/comments/{commentId}/reactions/{type}</c>.</summary>
    public static string ReactionPath(string project, int id, int commentId, string type) =>
        $"{CommentPath(project, id, commentId)}/reactions/{AdoPath.Segment(type)}";

    /// <summary>
    /// Gives the signed-in user's reaction <paramref name="type"/> to a comment (Comments Reactions - Create: <c>PUT</c>, no body;
    /// scope <c>vso.work_write</c>). Only the status decides.
    /// </summary>
    public async Task AddCommentReactionAsync(string project, int id, int commentId, string type, CancellationToken cancellationToken = default)
    {
        await EnsureOwnProjectAsync(id, cancellationToken).ConfigureAwait(false);
        await _http.PutWithoutBodyAsync(ReactionPath(project, id, commentId, type), apiVersion: ReactionsApiVersion, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Takes it back (Comments Reactions - Delete: <c>DELETE</c>, the same address).</summary>
    public async Task RemoveCommentReactionAsync(string project, int id, int commentId, string type, CancellationToken cancellationToken = default)
    {
        await EnsureOwnProjectAsync(id, cancellationToken).ConfigureAwait(false);
        await _http.DeleteAsync(ReactionPath(project, id, commentId, type), apiVersion: ReactionsApiVersion, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Adds a comment to work item <paramref name="id"/> (Add Work Item Comment:
    /// <c>POST {project}/_apis/wit/workItems/{id}/comments?format=markdown</c>, body <see cref="CommentBody"/>); the text is
    /// Markdown.
    /// </summary>
    public async Task<WorkItemComment> AddCommentAsync(string project, int id, string text, CancellationToken cancellationToken = default)
    {
        await EnsureOwnProjectAsync(id, cancellationToken).ConfigureAwait(false);
        return await _http.PostAsync(
            CommentsPath(project, id),
            CommentBody(text),
            AdoJsonContext.Default.WorkItemCommentCreate,
            AdoJsonContext.Default.WorkItemComment,
            AddCommentQuery,
            CommentsApiVersion,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The path of one comment, where it is read and changed.</summary>
    public static string CommentPath(string project, int id, int commentId) =>
        $"{CommentsPath(project, id)}/{commentId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>One comment as it is now, with its text and format (Comments - Get Comment).</summary>
    public Task<WorkItemComment> GetCommentAsync(string project, int id, int commentId, CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            CommentPath(project, id, commentId),
            AdoJsonContext.Default.WorkItemComment,
            apiVersion: CommentsApiVersion,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Changes a comment's text (Comments - Update Work Item Comment: <c>PATCH …/comments/{commentId}?format=markdown</c>, body
    /// <see cref="CommentBody"/>). The format is the one sent, so only for a comment that is Markdown already. Takes no
    /// version, so the caller reads the comment last, right before this one request: its project is checked before that read
    /// (<see cref="CheckProjectAsync"/>). Never sent twice, not even after a 429. Gives the comment as Azure DevOps has it then.
    /// </summary>
    public Task<WorkItemComment> UpdateCommentAsync(string project, CheckedWorkItem item, int commentId, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return _http.PatchOverReadAsync(
            CommentPath(project, item.Id, commentId),
            CommentBody(text),
            AdoJsonContext.Default.WorkItemCommentCreate,
            AdoJsonContext.Default.WorkItemComment,
            AddCommentQuery,
            CommentsApiVersion,
            cancellationToken);
    }

    /// <summary>
    /// The check that work item <paramref name="id"/> is in the connected project, for a write that has a read of its own between the check
    /// and the send. Throws as the writes do, with <see cref="AdoApiException.NothingWasSent"/>.
    /// </summary>
    public async Task<CheckedWorkItem> CheckProjectAsync(int id, CancellationToken cancellationToken = default)
    {
        await EnsureOwnProjectAsync(id, cancellationToken).ConfigureAwait(false);
        return new CheckedWorkItem(id);
    }

    /// <summary>The query of a new or changed comment: <c>format=markdown</c> (required by Add Work Item Comment 7.2-preview.4).</summary>
    public static AdoQuery AddCommentQuery => new() { { "format", "markdown" } };

    /// <summary>The body of a new comment: <c>{ "text": "…" }</c>.</summary>
    public static WorkItemCommentCreate CommentBody(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new WorkItemCommentCreate(text);
    }

    /// <summary>
    /// The work items linked to each of <paramref name="artifactUris"/> (Artifact Uri Query - Query,
    /// <c>POST {project}/_apis/wit/artifacturiquery</c> with <c>{ "artifactUris": [...] }</c>), in calls of at most
    /// <see cref="ArtifactUriBatchSize"/> URIs: the work items of a version's commits. Every URI asked for is
    /// in the answer, with no ids when nothing is linked to it; keys compare ignoring case. An empty list sends nothing.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<int>>> QueryArtifactUrisAsync(
        string project,
        IReadOnlyCollection<string> artifactUris,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(artifactUris);
        var found = new Dictionary<string, IReadOnlyList<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in artifactUris.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(ArtifactUriBatchSize))
        {
            var result = await _http.PostAsync(
                ArtifactUriQueryPath(project),
                new ArtifactUriQuery(chunk),
                AdoJsonContext.Default.ArtifactUriQuery,
                AdoJsonContext.Default.ArtifactUriQueryResult,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var answered = new Dictionary<string, IReadOnlyList<WorkItemReference>?>(
                result.ArtifactUrisQueryResult ?? new Dictionary<string, IReadOnlyList<WorkItemReference>?>(),
                StringComparer.OrdinalIgnoreCase);
            foreach (var uri in chunk)
            {
                found[uri] = answered.TryGetValue(uri, out var items) && items is not null
                    ? [.. items.Select(i => i.Id).Where(id => id > 0).Distinct()]
                    : [];
            }
        }

        return found;
    }

    /// <summary>The most URIs sent in one Artifact Uri Query (not documented; chosen, see "Quirks found").</summary>
    public const int ArtifactUriBatchSize = 500;

    /// <summary>The path of the artifact URI query endpoint.</summary>
    public static string ArtifactUriQueryPath(string project) => $"{AdoPath.Segment(project)}/_apis/wit/artifacturiquery";

    /// <summary>
    /// The states <paramref name="type"/> allows in <paramref name="project"/>, in workflow order
    /// (<c>GET {project}/_apis/wit/workitemtypes/{type}/states</c>).
    /// </summary>
    public Task<IReadOnlyList<WorkItemStateColor>> ListStatesAsync(string project, string type, CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{AdoPath.Segment(project)}/_apis/wit/workitemtypes/{AdoPath.Segment(type)}/states",
            AdoJsonContext.Default.AdoListWorkItemStateColor,
            cancellationToken: cancellationToken);

    /// <summary>
    /// One work item type in <paramref name="project"/>, for its colour (<c>GET {project}/_apis/wit/workitemtypes/{type}</c>).
    /// One type at a time: the list of every type (<c>wit/workitemtypes</c>) carries each type's whole form layout as
    /// XML, so it is many times larger than the few types a list shows.
    /// </summary>
    public Task<WorkItemTypeInfo> GetTypeAsync(string project, string type, CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            $"{AdoPath.Segment(project)}/_apis/wit/workitemtypes/{AdoPath.Segment(type)}",
            AdoJsonContext.Default.WorkItemTypeInfo,
            cancellationToken: cancellationToken);

    /// <summary>Applies <paramref name="operations"/> to a work item (<c>PATCH _apis/wit/workitems/{id}</c>, JSON Patch).</summary>
    public async Task<WorkItem> UpdateAsync(int id, IReadOnlyList<JsonPatchOperation> operations, CancellationToken cancellationToken = default)
    {
        await EnsureOwnProjectAsync(id, cancellationToken).ConfigureAwait(false);
        return await _http.PatchJsonPatchAsync(WorkItemPath(id), operations, AdoJsonContext.Default.WorkItem, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The query of an edit: <c>$expand=all</c>, so the answer holds every field, link and text format as a details read
    /// does; with <c>validateOnly=true</c> the changes are checked and nothing is saved.
    /// </summary>
    public static AdoQuery EditQuery(bool validateOnly) =>
        validateOnly ? new() { { "validateOnly", "true" }, { "$expand", "all" } } : new() { { "$expand", "all" } };

    /// <summary>
    /// Saves an edit of several fields in one request (Work Items - Update, <see cref="CreateApiVersion"/>, which documents the
    /// text format operations), never sent again after a 503: the first may have been saved.
    /// </summary>
    public Task<WorkItem> EditAsync(int id, IReadOnlyList<JsonPatchOperation> operations, CancellationToken cancellationToken = default) =>
        EditAsync(id, operations, validateOnly: false, cancellationToken);

    /// <summary>The same request with <c>validateOnly=true</c>: nothing is saved, a refusal throws, and the answer is the item as it would be.</summary>
    public Task<WorkItem> ValidateEditAsync(int id, IReadOnlyList<JsonPatchOperation> operations, CancellationToken cancellationToken = default) =>
        EditAsync(id, operations, validateOnly: true, cancellationToken);

    private async Task<WorkItem> EditAsync(int id, IReadOnlyList<JsonPatchOperation> operations, bool validateOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operations);
        if (operations is not [{ Op: JsonPatchOperationType.Test, Path: "/rev" }, ..])
        {
            throw new ArgumentException("An edit starts with a test of the revision it was made from.", nameof(operations));
        }

        await EnsureOwnProjectAsync(id, cancellationToken).ConfigureAwait(false);
        return await _http.PatchJsonPatchOnceAsync(
            WorkItemPath(id), operations, AdoJsonContext.Default.WorkItem, EditQuery(validateOnly), CreateApiVersion, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uploads a file for the texts of work item <paramref name="id"/> (Attachments - Create, a simple upload:
    /// <c>POST {project}/_apis/wit/attachments?fileName=…</c>). It is not added to the work item's attachments: a text names its address.
    /// </summary>
    public async Task<UploadedAttachment> UploadAttachmentAsync(
        string project, int id, string fileName, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        await EnsureOwnProjectAsync(id, cancellationToken).ConfigureAwait(false);
        var path = AttachmentsPath(project);
        return await _http.PostBytesOnceAsync(
            path, path, content, AdoJsonContext.Default.UploadedAttachment, AttachmentQuery(fileName), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The path a file is uploaded to: <c>{project}/_apis/wit/attachments</c>.</summary>
    public static string AttachmentsPath(string project) => $"{AdoPath.Segment(project)}/_apis/wit/attachments";

    /// <summary>The query of an upload: <c>fileName</c>.</summary>
    public static AdoQuery AttachmentQuery(string fileName) => new() { { "fileName", fileName } };

    // The one check every change of an existing work item passes, read now: the item may be from a link, or moved since.
    private async Task EnsureOwnProjectAsync(int id, CancellationToken cancellationToken)
    {
        if (_ownProject is null)
        {
            return;
        }

        var number = id.ToString(CultureInfo.InvariantCulture);
        string? project;
        bool own;
        bool found;
        try
        {
            var read = await GetBatchAsync([id], [WorkItem.TeamProjectField], cancellationToken).ConfigureAwait(false);
            found = read.Count == 1;
            project = found ? read[0].TeamProject : null;
            own = await IsOwnProjectAsync(project, cancellationToken).ConfigureAwait(false);
        }
        catch (AdoApiException ex)
        {
            throw new AdoApiException(
                ex.Kind,
                $"Nothing was sent: could not check which project work item {number} is in. {ex.Message}",
                ex.StatusCode,
                ex.RequestPath,
                ex.ServerMessage,
                ex.TypeKey,
                ex.RetryAfter,
                ex)
            { NothingWasSent = true };
        }

        if (!found)
        {
            throw new AdoApiException(AdoErrorKind.NotFound, $"Nothing was sent: work item {number} was deleted, or the token cannot read it.") { NothingWasSent = true };
        }

        if (!own)
        {
            throw new AdoApiException(
                AdoErrorKind.OtherProject,
                project is null
                    ? $"Nothing was sent: Azure DevOps did not say which project work item {number} is in."
                    : $"Nothing was sent: work item {number} is in {project}. It is read-only here.")
            { NothingWasSent = true };
        }
    }

    /// <summary>
    /// The api-version of a create: Work Items - Create 7.2-preview.3, the version the reference documents beside the
    /// <c>multilineFieldsFormat</c> operations that save a large text as Markdown.
    /// </summary>
    public const string CreateApiVersion = "7.2-preview.3";

    /// <summary>The path of Work Items - Create: <c>{project}/_apis/wit/workitems/${type}</c> (the <c>$</c> is literal).</summary>
    public static string CreatePath(string project, string type) =>
        $"{AdoPath.Segment(project)}/_apis/wit/workitems/${AdoPath.Segment(type)}";

    /// <summary>The query of a create: <c>validateOnly=true</c> checks the changes without saving a work item.</summary>
    public static AdoQuery CreateQuery(bool validateOnly) => validateOnly ? new() { { "validateOnly", "true" } } : [];

    /// <summary>The operation that sets a field.</summary>
    public static JsonPatchOperation FieldOperation(string field, string value) => JsonPatchOperation.Add($"/fields/{field}", value);

    /// <summary>The operation that says a large text field's value is Markdown (Azure DevOps otherwise reads it as HTML).</summary>
    public static JsonPatchOperation MarkdownOperation(string field) => JsonPatchOperation.Add($"/multilineFieldsFormat/{field}", "Markdown");

    /// <summary>The operation that links the new item under its parent (<c>System.LinkTypes.Hierarchy-Reverse</c>).</summary>
    public static JsonPatchOperation ParentOperation(Uri parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return JsonPatchOperation.Add(
            "/relations/-",
            new WorkItemLinkValue(WorkItem.ParentRelation, parent.AbsoluteUri),
            AdoJsonContext.Default.WorkItemLinkValue);
    }

    /// <summary>The address a relation gives work item <paramref name="id"/>: <c>{organisation}/_apis/wit/workItems/{id}</c>.</summary>
    public Uri WorkItemUrl(int id) =>
        new(_http.Organization.BaseUri, $"_apis/wit/workItems/{id.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>Creates a work item of <paramref name="type"/> (Work Items - Create, JSON Patch), never sent again after a 503.</summary>
    public Task<WorkItem> CreateAsync(string project, string type, IReadOnlyList<JsonPatchOperation> operations, CancellationToken cancellationToken = default) =>
        _http.PostJsonPatchOnceAsync(CreatePath(project, type), operations, AdoJsonContext.Default.WorkItem, CreateQuery(false), CreateApiVersion, cancellationToken);

    /// <summary>The same request with <c>validateOnly=true</c>: nothing is saved; a refusal throws.</summary>
    public Task ValidateCreateAsync(string project, string type, IReadOnlyList<JsonPatchOperation> operations, CancellationToken cancellationToken = default) =>
        _http.PostJsonPatchAsync(CreatePath(project, type), operations, CreateQuery(true), CreateApiVersion, cancellationToken);

    /// <summary>The fields a work item type has (<c>GET {project}/_apis/wit/workitemtypes/{type}/fields</c>).</summary>
    public Task<IReadOnlyList<WorkItemFieldInfo>> ListTypeFieldsAsync(string project, string type, CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{AdoPath.Segment(project)}/_apis/wit/workitemtypes/{AdoPath.Segment(type)}/fields",
            AdoJsonContext.Default.AdoListWorkItemFieldInfo,
            cancellationToken: cancellationToken);

    /// <summary>The path of the WIQL endpoint, for tests and the docs.</summary>
    public static string WiqlPath(string project) => $"{AdoPath.Segment(project)}/_apis/wit/wiql";

    /// <summary>The path of the batch read endpoint.</summary>
    public const string BatchPath = "_apis/wit/workitemsbatch";

    /// <summary>The path an update of work item <paramref name="id"/> is sent to.</summary>
    public static string WorkItemPath(int id) => $"_apis/wit/workitems/{id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The body of one batch read.</summary>
    public static WorkItemBatchRequest BatchBody(IReadOnlyList<int> ids, IReadOnlyList<string> fields) => new(ids, fields, "omit");

    /// <summary>
    /// The patch that sets the state: a <c>test</c> of <c>/rev</c> first, so the update fails when someone changed the
    /// work item since it was read, instead of overwriting their change.
    /// </summary>
    public static IReadOnlyList<JsonPatchOperation> StatePatch(int rev, string state) =>
    [
        JsonPatchOperation.Test("/rev", rev),
        JsonPatchOperation.Add($"/fields/{WorkItem.StateField}", state),
    ];

    /// <summary>
    /// The patch that changes one large text that is Markdown already, with the same <c>/rev</c> test. It names the format the text has:
    /// what an update without it does to the format is not documented.
    /// </summary>
    public static IReadOnlyList<JsonPatchOperation> MarkdownTextPatch(int rev, string field, string text) =>
        [RevisionOperation(rev), FieldOperation(field, text), MarkdownOperation(field)];

    /// <summary>The patch that assigns the work item to <paramref name="assignee"/> (a unique name), with the same <c>/rev</c> test.</summary>
    public static IReadOnlyList<JsonPatchOperation> AssignPatch(int rev, string assignee) =>
    [
        JsonPatchOperation.Test("/rev", rev),
        JsonPatchOperation.Add($"/fields/{WorkItem.AssignedToField}", assignee),
    ];

    /// <summary>
    /// The patch that moves the work item to the iteration <paramref name="iterationPath"/> (a sprint, or the team's backlog
    /// iteration), with the same <c>/rev</c> test: a change made since it was read fails instead of being overwritten.
    /// </summary>
    public static IReadOnlyList<JsonPatchOperation> IterationPatch(int rev, string iterationPath) =>
    [
        JsonPatchOperation.Test("/rev", rev),
        JsonPatchOperation.Add($"/fields/{WorkItem.IterationPathField}", iterationPath),
    ];

    /// <summary>
    /// The patch that leaves the work item unassigned (<c>remove</c> on <c>/fields/System.AssignedTo</c>), with the same
    /// <c>/rev</c> test: Undo of Assign to me on an item nobody had.
    /// </summary>
    public static IReadOnlyList<JsonPatchOperation> UnassignPatch(int rev) =>
    [
        JsonPatchOperation.Test("/rev", rev),
        JsonPatchOperation.Remove($"/fields/{WorkItem.AssignedToField}"),
    ];

    /// <summary>
    /// The patch that sets the work item's tags, with the same <c>/rev</c> test: <paramref name="tags"/> as one text with
    /// "; " between them, or <c>remove</c> on the field when none are left.
    /// </summary>
    public static IReadOnlyList<JsonPatchOperation> TagsPatch(int rev, IReadOnlyList<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return
        [
            JsonPatchOperation.Test("/rev", rev),
            tags.Count == 0
                ? JsonPatchOperation.Remove($"/fields/{WorkItem.TagsField}")
                : JsonPatchOperation.Add($"/fields/{WorkItem.TagsField}", string.Join("; ", tags)),
        ];
    }

    /// <summary>The operation that fails the whole patch when someone changed the work item since revision <paramref name="rev"/>.</summary>
    public static JsonPatchOperation RevisionOperation(int rev) => JsonPatchOperation.Test("/rev", rev);

    /// <summary>The operation that empties a field.</summary>
    public static JsonPatchOperation RemoveFieldOperation(string field) => JsonPatchOperation.Remove($"/fields/{field}");

    /// <summary>The operation that removes the link at <paramref name="index"/> of the revision read.</summary>
    public static JsonPatchOperation RemoveRelationOperation(int index) =>
        JsonPatchOperation.Remove($"/relations/{index.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>A text literal for WIQL: in single quotes, a quote doubled.</summary>
    public static string WiqlLiteral(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new StringBuilder("'").Append(value.Replace("'", "''", StringComparison.Ordinal)).Append('\'').ToString();
    }
}

/// <summary>A work item that was found to be in the connected project (<see cref="WorkItemsClient.CheckProjectAsync"/>): only that check makes one.</summary>
public sealed class CheckedWorkItem
{
    internal CheckedWorkItem(int id) => Id = id;

    public int Id { get; }
}
