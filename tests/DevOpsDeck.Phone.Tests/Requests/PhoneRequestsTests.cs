using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Requests;

namespace DevOpsDeck.Phone.Tests.Requests;

/// <summary>
/// The client methods the phone's code names are exactly the reads <see cref="PhoneRequests"/> lists and the writes
/// <see cref="PhoneWrites"/> lists, and the writes are named in one place. Read from the built assemblies, so whatever the
/// source looks like, a call to a client method is seen.
/// </summary>
public sealed class PhoneRequestsTests
{
    /// <summary>
    /// Client methods that <c>DevOpsDeck.Core</c> calls for the desktop app and the phone never does (the handler
    /// refuses them on the phone). Reads, each: a write never belongs here.
    /// </summary>
    private static readonly string[] _coreOnlyReads =
    [
        "BuildClient.GetDefinitionAsync",
        "BuildClient.ListDefinitionsAsync",
        "CoreClient.ListTeamMembersAsync",
        "GitClient.GetCommonCommitAsync",
        "GitClient.GetIterationChangesSinceAsync",
        "GitClient.ListAbandonedPullRequestsAsync",
        "GitClient.ListLabelsAsync",
        "TestClient.GetCoverageModulesAsync",
    ];

    /// <summary>Members of the client library, of whatever type, that send nothing.</summary>
    private static readonly string[] _notRequests =
    [
        "AdoHttp.BuildUri",
        "AdoHttp.ReadBoundedAsync",
        "AdoHttp.WithoutRetries",
        "AdoOrganization.HostOf",
        "AdoOrganization.IsGraphAvatar",
        "AdoOrganization.IsIdentitiesRead",
        "AdoOrganization.IsSearch",
        "AdoOrganization.Owns",
        "AdoOrganization.TryParse",
        "AdoPath.Segment",
        "ApprovalsClient.ApprovalsPath",
        "ApprovalsClient.UpdateBody",
        "ArtifactUris.Commit",
        "ArtifactUris.TryParse",
        "AttachmentAddress.OfPullRequest",
        "AttachmentAddress.OfWorkItem",
        "Build.GetTemplateParameter",
        "BuildClient.DefinitionsText",
        "GitClient.AttachmentPath",
        "GitClient.AutoCompleteBody",
        "GitClient.CommentPath",
        "GitClient.CommentUpdateBody",
        "GitClient.DescriptionBody",
        "GitClient.DraftBody",
        "GitClient.RefsPath",
        "GitClient.TagBody",
        "GitClient.IsObjectId",
        "GitClient.LikesPath",
        "GitClient.PullRequestPath",
        "GitClient.NewThreadBody",
        "GitClient.ThreadsPath",
        "GitClient.VoteBody",
        "GitClient.VotePath",
        "GitRefs.Branch",
        "GitRefs.IsBranch",
        "GitRefs.Tag",
        "GitVersionDescriptor.Branch",
        "GitVersionDescriptor.Commit",
        "BuildClient.RetryStage",
        "BuildClient.StagePath",
        "PipelinesClient.PlainRunBody",
        "PipelinesClient.PreviewBody",
        "PipelinesClient.RunBody",
        "PipelinesClient.RunsPath",
        "WorkItem.GetString",
        "WorkItemsClient.AttachmentQuery",
        "WorkItemsClient.AttachmentsPath",
        "WorkItemsClient.CommentBody",
        "WorkItemsClient.CommentPath",
        "WorkItemsClient.CommentsPath",
        "WorkItemsClient.EditQuery",
        "WorkItemsClient.MarkdownTextPatch",
        "WorkItemsClient.ReactionPath",
        "WorkItemsClient.StatePatch",
        "WorkItemsClient.WiqlLiteral",
        "WorkItemsClient.WorkItemPath",
    ];

    /// <summary>What a request and an answer are made of: nothing here sends.</summary>
    private static readonly string[] _messages =
        ["HttpContent", "HttpHeaders", "HttpMethod", "HttpRequestMessage", "HttpResponseHeaders", "HttpResponseMessage", "HttpVersion"];

    private static readonly Dictionary<short, OpCode> _operations =
        typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    private static readonly Assembly _client = typeof(AdoHttp).Assembly;

    /// <summary>How every write of the clients is named; no read is.</summary>
    private static readonly string[] _writeVerbs =
    [
        "Add", "Remove", "Create", "Set", "Update", "Delete", "Cancel", "Retry", "Requeue", "Like", "Unlike", "Run", "Reorder",
        "Reactivate", "Patch", "Post", "Put", "Validate", "Preview", "Send", "Upload",
    ];

    [Test]
    public async Task The_phones_code_calls_only_the_client_methods_in_the_list()
    {
        var called = ClientMethodsIn(typeof(PhoneRequests).Assembly.Location);
        await Assert.That(called.Except(Listed()).Except(Writes())).IsEmpty();
        await Assert.That(Writes().Except(called)).IsEmpty();
    }

    /// <summary>A twenty-third write is a decision, not a line somebody adds.</summary>
    [Test]
    public async Task There_are_exactly_twenty_two_writes() =>
        await Assert.That(PhoneWrites.All.Select(w => $"{w.Request.Client} {w.Request.Method} {w.Request.Path}?{w.Query} {w.MediaType}")).IsEquivalentTo(
        [
            "WorkItemsClient.AddCommentAsync POST {name}/_apis/wit/workItems/{n}/comments?format=markdown&api-version=7.2-preview.4 application/json",
            "GitClient.CreateThreadAsync POST {name}/_apis/git/repositories/{id}/pullRequests/{n}/threads?api-version=7.1 application/json",
            "WorkItemsClient.UpdateCommentAsync PATCH {name}/_apis/wit/workItems/{n}/comments/{n}?format=markdown&api-version=7.2-preview.4 application/json",
            "GitClient.UpdateCommentAsync PATCH {name}/_apis/git/repositories/{id}/pullRequests/{n}/threads/{n}/comments/{n}?api-version=7.1 application/json",
            "GitClient.LikeCommentAsync POST {name}/_apis/git/repositories/{id}/pullRequests/{n}/threads/{n}/comments/{n}/likes?api-version=7.1 ",
            "GitClient.UnlikeCommentAsync DELETE {name}/_apis/git/repositories/{id}/pullRequests/{n}/threads/{n}/comments/{n}/likes?api-version=7.1 ",
            "WorkItemsClient.AddCommentReactionAsync PUT {name}/_apis/wit/workItems/{n}/comments/{n}/reactions/{reaction}?api-version=7.1-preview.1 ",
            "WorkItemsClient.RemoveCommentReactionAsync DELETE {name}/_apis/wit/workItems/{n}/comments/{n}/reactions/{reaction}?api-version=7.1-preview.1 ",
            "WorkItemsClient.UpdateAsync PATCH _apis/wit/workitems/{n}?api-version=7.1 application/json-patch+json",
            "WorkItemsClient.EditAsync PATCH _apis/wit/workitems/{n}?$expand=all&api-version=7.2-preview.3 application/json-patch+json",
            "ApprovalsClient.UpdateAsync PATCH {name}/_apis/pipelines/approvals?api-version=7.1 application/json",
            "WorkItemsClient.UploadAttachmentAsync POST {name}/_apis/wit/attachments?fileName={image}&api-version=7.1 application/octet-stream",
            "GitClient.SetVoteAsync PUT {name}/_apis/git/repositories/{id}/pullRequests/{n}/reviewers/{id}?api-version=7.1 application/json",
            "GitClient.SetAutoCompleteAsync PATCH {name}/_apis/git/repositories/{id}/pullRequests/{n}?api-version=7.1 application/json",
            "GitClient.CancelAutoCompleteAsync PATCH {name}/_apis/git/repositories/{id}/pullRequests/{n}?api-version=7.1 application/json",
            "GitClient.SetDraftAsync PATCH {name}/_apis/git/repositories/{id}/pullRequests/{n}?api-version=7.1 application/json",
            "GitClient.UpdateDescriptionAsync PATCH {name}/_apis/git/repositories/{id}/pullRequests/{n}?api-version=7.1 application/json",
            "GitClient.UploadAttachmentAsync POST {name}/_apis/git/repositories/{id}/pullRequests/{n}/attachments/{name}?api-version=7.1 application/octet-stream",
            "PipelinesClient.PreviewRunAsync POST {name}/_apis/pipelines/{n}/runs?api-version=7.1 application/json",
            "PipelinesClient.RunAsync POST {name}/_apis/pipelines/{n}/runs?api-version=7.1 application/json",
            "BuildClient.RetryStageAsync PATCH {name}/_apis/build/builds/{n}/stages/{stage}?api-version=7.1 application/json",
            "GitClient.CreateTagAsync POST {name}/_apis/git/repositories/{name}/refs?api-version=7.1 application/json",
        ]);

    /// <summary>One class sends the writes and allows them: nothing else in the app names either.</summary>
    [Test]
    public async Task Only_the_send_step_writes()
    {
        string[] wanted = [.. Writes(), "WritePermit.Allow"];
        var callers = CallersIn(typeof(PhoneRequests).Assembly.Location, wanted);
        await Assert.That(callers.Select(c => c.Called).Distinct()).IsEquivalentTo(wanted);
        await Assert.That(callers.Select(c => c.Caller).Distinct()).IsEquivalentTo(["SendStep"]);
    }

    /// <summary>What the two tests around this one rest on: a jump table in the code does not make the reader lose its place.</summary>
    [Test]
    public async Task A_call_after_a_switch_is_found()
    {
        await Assert.That(AfterASwitch.Run(3)).IsEqualTo(14);
        await Assert.That(CallersIn(typeof(AfterASwitch).Assembly.Location, ["AfterASwitch.Called"])).IsEquivalentTo([("PhoneRequestsTests", "AfterASwitch.Called")]);
    }

    /// <summary>The way to a write is a tap: only the page's own method, and nothing in the app without screens, starts one.</summary>
    [Test]
    public async Task Nothing_sends_a_comment_by_itself()
    {
        string[] steps = ["SendStep.CommentOnWorkItemAsync", "SendStep.CommentOnPullRequestAsync"];
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, steps).Select(c => c.Caller).Distinct()).IsEquivalentTo(["CommentPage"]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["CommentPage.SendAsync"])).IsEmpty();

        // A change of one goes the same way: one class reads and sends it, and only the page's own method starts that.
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["SendStep.ChangeOnWorkItemAsync", "SendStep.ChangeOnPullRequestAsync"]).Select(c => c.Caller).Distinct())
            .IsEquivalentTo(["OwnCommentText"]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["SendStep.ChangeLongTextAsync"])).IsEquivalentTo([("LongText", "SendStep.ChangeLongTextAsync")]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["SendStep.ChangeDescriptionAsync"])).IsEquivalentTo([("PullRequestDescription", "SendStep.ChangeDescriptionAsync")]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["OwnCommentText.SendAsync", "LongText.SendAsync", "PullRequestDescription.SendAsync"])).IsEmpty();
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["IEditedText.SendAsync"])).IsEquivalentTo([("CommentEdit", "IEditedText.SendAsync")]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["CommentEdit.SaveAsync"])).IsEquivalentTo([("CommentPage", "CommentEdit.SaveAsync")]);

        // A like goes at the tap on the thumb, and nothing without screens starts one.
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["SendStep.LikeCommentAsync"])).IsEquivalentTo([("CommentLikes", "SendStep.LikeCommentAsync")]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["CommentLikes.TapAsync"])).IsEmpty();

        // A reaction goes at the tap on a chip or one of the six, and nothing without screens starts one.
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["SendStep.ReactAsync"])).IsEquivalentTo([("ReactionTaps", "SendStep.ReactAsync")]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["ReactionTaps.TapAsync"])).IsEmpty();

        // An image goes in the same tap, before the text, and in no other way.
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["SendStep.UploadImageAsync"])).IsEquivalentTo([("CommentPage", "SendStep.UploadImageAsync")]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["SendStep.UploadPullRequestImageAsync"])).IsEquivalentTo([("CommentPage", "SendStep.UploadPullRequestImageAsync")]);
        await Assert.That(CallersIn(typeof(PhoneRequests).Assembly.Location, ["CommentPage.UploadImagesAsync"]).Distinct()).IsEquivalentTo([("CommentPage", "CommentPage.UploadImagesAsync")]);

        // The screen to write on is opened by the screens, never by a link or a start; only a saved stack brings it back.
        // The way to change a comment stands beside it, for a screen to open.
        var makers = CallersIn(typeof(PhoneRequests).Assembly.Location, ["CommentScreen..ctor"]).Select(c => c.Caller).Distinct();
        await Assert.That(makers.Except(["CommentScreen", "NavigationJsonContext", "OwnComments"])).IsEmpty();
    }

    /// <summary>The same for a state: the screens tap and confirm, and the app without screens does neither.</summary>
    [Test]
    public async Task Nothing_changes_a_state_by_itself()
    {
        var phone = typeof(PhoneRequests).Assembly.Location;
        await Assert.That(CallersIn(phone, ["SendStep.ChangeStateAsync"]).Select(c => c.Caller)).IsEquivalentTo(["StateChanges"]);
        await Assert.That(CallersIn(phone, ["StateChanges.TapAsync", "StateChanges.ConfirmAsync"])).IsEmpty();

        // Both send in one way, and nothing else of the class does.
        await Assert.That(CallersIn(phone, ["StateChanges.SendAsync"])).IsEquivalentTo([("StateChanges", "StateChanges.SendAsync"), ("StateChanges", "StateChanges.SendAsync")]);
        await Assert.That(CallersIn(phone, ["StateSheet..ctor"]).Select(c => c.Caller).Distinct().Except(["StateSheet", "NavigationJsonContext"])).IsEmpty();
    }

    /// <summary>And for an approval: the screens tap and confirm, Android's yes makes the one permission there is, and one class uses it.</summary>
    [Test]
    public async Task Nothing_answers_an_approval_by_itself()
    {
        var phone = typeof(PhoneRequests).Assembly.Location;
        await Assert.That(CallersIn(phone, ["SendStep.AnswerApprovalAsync"])).IsEquivalentTo([("ApprovalAnswers", "SendStep.AnswerApprovalAsync")]);
        await Assert.That(CallersIn(phone, ["AnswerPermission..ctor"])).IsEquivalentTo([("ApprovalAnswers", "AnswerPermission..ctor")]);
        await Assert.That(CallersIn(phone, ["AnswerPermission.TryUse"])).IsEquivalentTo([("SendStep", "AnswerPermission.TryUse")]);
        await Assert.That(CallersIn(phone, ["ApprovalAnswers.Tap", "ApprovalAnswers.ConfirmAsync"])).IsEmpty();
        await Assert.That(CallersIn(phone, ["ApprovalAnswers.AnswerAsync"])).IsEquivalentTo([("ApprovalAnswers", "ApprovalAnswers.AnswerAsync")]);
        await Assert.That(CallersIn(phone, ["ApprovalAskSheet..ctor"]).Select(c => c.Caller).Distinct().Except(["ApprovalAskSheet", "AnswerSheets"])).IsEmpty();
    }

    /// <summary>And for a deployment, which starts something: one class checks and starts it, for the screens' taps only, with the one permission that Android's yes makes.</summary>
    [Test]
    public async Task Nothing_starts_a_deployment_by_itself()
    {
        var phone = typeof(PhoneRequests).Assembly.Location;
        await Assert.That(CallersIn(phone, ["SendStep.CheckRunAsync", "SendStep.StartRunAsync"]))
            .IsEquivalentTo([("DeploymentStarts", "SendStep.CheckRunAsync"), ("DeploymentStarts", "SendStep.StartRunAsync")]);
        await Assert.That(CallersIn(phone, ["PipelinesClient.RunAsync", "PipelinesClient.PreviewRunAsync"]))
            .IsEquivalentTo([("SendStep", "PipelinesClient.RunAsync"), ("SendStep", "PipelinesClient.PreviewRunAsync")]);
        await Assert.That(CallersIn(phone, ["RunPermission..ctor"])).IsEquivalentTo([("DeploymentStarts", "RunPermission..ctor")]);
        await Assert.That(CallersIn(phone, ["RunPermission.TryUse"])).IsEquivalentTo([("SendStep", "RunPermission.TryUse")]);
        await Assert.That(CallersIn(phone, ["SendStep.RollBackAsync"])).IsEquivalentTo([("DeploymentStarts", "SendStep.RollBackAsync")]);
        await Assert.That(CallersIn(phone, ["BuildClient.RetryStageAsync"])).IsEquivalentTo([("SendStep", "BuildClient.RetryStageAsync")]);
        await Assert.That(CallersIn(phone, ["RollBackPermission..ctor"])).IsEquivalentTo([("DeploymentStarts", "RollBackPermission..ctor")]);
        await Assert.That(CallersIn(phone, ["RollBackPermission.TryUse"])).IsEquivalentTo([("SendStep", "RollBackPermission.TryUse")]);
        await Assert.That(CallersIn(phone, ["DeploymentStarts.Ask"])).IsEquivalentTo([("DeployPage", "DeploymentStarts.Ask")]);
        await Assert.That(CallersIn(phone, ["SendStep.set_MayStartDeployments"])).IsEquivalentTo([("PhoneApp", "SendStep.set_MayStartDeployments")]);
        await Assert.That(CallersIn(phone, ["DeploymentStarts.CheckAsync"])).IsEquivalentTo([("DeployPage", "DeploymentStarts.CheckAsync")]);
        await Assert.That(CallersIn(phone, ["DeploymentStarts.ConfirmAsync", "DeployPage.CheckAsync", "PhoneApp.TurnDeploymentsOnAsync"])).IsEmpty();
        await Assert.That(CallersIn(phone, ["DeploymentStarts.StartAsync"])).IsEquivalentTo([("DeploymentStarts", "DeploymentStarts.StartAsync")]);
        await Assert.That(CallersIn(phone, ["DeployQuestion..ctor"])).IsEquivalentTo([("DeploymentStarts", "DeployQuestion..ctor"), ("DeploymentStarts", "DeployQuestion..ctor")]);
        await Assert.That(CallersIn(phone, ["DeployAskScreen..ctor"]).Select(c => c.Caller).Distinct().Except(["DeployAskScreen", "DeploySheets"])).IsEmpty();

        // The switch is stored as on in one place, after Android's yes; it is read from the file at a start.
        await Assert.That(CallersIn(phone, ["PhoneProject.set_StartDeployments"]).Select(c => c.Caller).Distinct().Except(["PhoneProject", "PhoneApp", "PhoneJsonContext", "SettingsJsonContext"])).IsEmpty();
    }

    /// <summary>And for a tag, which cannot be taken back and may start something: a screen's tap confirms it, Android's yes makes its one permission, and one class sends it.</summary>
    [Test]
    public async Task Nothing_tags_by_itself()
    {
        var phone = typeof(PhoneRequests).Assembly.Location;
        await Assert.That(CallersIn(phone, ["SendStep.CreateTagAsync"])).IsEquivalentTo([("VersionTags", "SendStep.CreateTagAsync")]);
        await Assert.That(CallersIn(phone, ["GitClient.CreateTagAsync"])).IsEquivalentTo([("SendStep", "GitClient.CreateTagAsync")]);
        await Assert.That(CallersIn(phone, ["TagPermission..ctor"])).IsEquivalentTo([("VersionTags", "TagPermission..ctor")]);
        await Assert.That(CallersIn(phone, ["TagPermission.TryUse"])).IsEquivalentTo([("SendStep", "TagPermission.TryUse")]);
        await Assert.That(CallersIn(phone, ["VersionTags.CreateAsync"])).IsEquivalentTo([("VersionTags", "VersionTags.CreateAsync")]);
        await Assert.That(CallersIn(phone, ["VersionTags.ConfirmAsync"])).IsEquivalentTo([("TagPage", "VersionTags.ConfirmAsync")]);
        await Assert.That(CallersIn(phone, ["TagPage.ConfirmAsync"])).IsEmpty();
        await Assert.That(CallersIn(phone, ["TagScreen..ctor"]).Select(c => c.Caller).Distinct().Except(["TagScreen", "NavigationJsonContext"])).IsEmpty();
    }

    /// <summary>And for a vote: the screens choose and confirm, a yes makes the one permission there is, and only the app itself says whether pull requests may be changed.</summary>
    [Test]
    public async Task Nothing_votes_by_itself()
    {
        var phone = typeof(PhoneRequests).Assembly.Location;
        await Assert.That(CallersIn(phone, ["SendStep.VoteAsync"])).IsEquivalentTo([("PullRequestVotes", "SendStep.VoteAsync")]);
        await Assert.That(CallersIn(phone, ["VotePermission..ctor"])).IsEquivalentTo([("PullRequestVotes", "VotePermission..ctor")]);
        await Assert.That(CallersIn(phone, ["VotePermission.TryUse"])).IsEquivalentTo([("SendStep", "VotePermission.TryUse")]);
        await Assert.That(CallersIn(phone, ["SendStep.set_MayChangePullRequests"])).IsEquivalentTo([("PhoneApp", "SendStep.set_MayChangePullRequests")]);
        await Assert.That(CallersIn(phone, ["PullRequestVotes.TapAsync"])).IsEmpty();

        // What it shares with auto-complete: only the screens confirm, and that is the one way to the send.
        await Assert.That(CallersIn(phone, ["PullRequestWrite`2.ConfirmAsync"])).IsEmpty();
        await Assert.That(CallersIn(phone, ["PullRequestWrite`2.WriteAsync", "PullRequestWrite`2.ReadAndSendAsync", "PullRequestWrite`2.SendAsync", "PullRequestWrite`2.PermissionFor"])).IsEquivalentTo(
        [
            ("PullRequestWrite`2", "PullRequestWrite`2.WriteAsync"), ("PullRequestWrite`2", "PullRequestWrite`2.ReadAndSendAsync"),
            ("PullRequestWrite`2", "PullRequestWrite`2.SendAsync"), ("PullRequestWrite`2", "PullRequestWrite`2.PermissionFor"),
        ]);
        await Assert.That(CallersIn(phone, ["VoteAskSheet..ctor"]).Select(c => c.Caller).Distinct().Except(["VoteAskSheet", "PhoneApp"])).IsEmpty();
        await Assert.That(CallersIn(phone, ["VoteSheet..ctor"]).Select(c => c.Caller).Distinct().Except(["VoteSheet"])).IsEmpty();
    }

    /// <summary>And for auto-complete.</summary>
    [Test]
    public async Task Nothing_sets_or_cancels_auto_complete_by_itself()
    {
        var phone = typeof(PhoneRequests).Assembly.Location;
        await Assert.That(CallersIn(phone, ["SendStep.SetAutoCompleteAsync", "SendStep.CancelAutoCompleteAsync"]))
            .IsEquivalentTo([("PullRequestAutoComplete", "SendStep.SetAutoCompleteAsync"), ("PullRequestAutoComplete", "SendStep.CancelAutoCompleteAsync")]);
        await Assert.That(CallersIn(phone, ["AutoCompletePermission..ctor"])).IsEquivalentTo([("PullRequestAutoComplete", "AutoCompletePermission..ctor")]);
        await Assert.That(CallersIn(phone, ["AutoCompletePermission.TryUse"]).Distinct()).IsEquivalentTo([("SendStep", "AutoCompletePermission.TryUse")]);
        await Assert.That(CallersIn(phone, ["PullRequestAutoComplete.TapAsync", "PullRequestAutoComplete.Choose"])).IsEmpty();
        await Assert.That(CallersIn(phone, ["AutoCompleteAskSheet..ctor"]).Select(c => c.Caller).Distinct().Except(["AutoCompleteAskSheet", "PhoneApp"])).IsEmpty();
    }

    /// <summary>And for a draft.</summary>
    [Test]
    public async Task Nothing_publishes_by_itself()
    {
        var phone = typeof(PhoneRequests).Assembly.Location;
        await Assert.That(CallersIn(phone, ["SendStep.PublishAsync"])).IsEquivalentTo([("PullRequestPublish", "SendStep.PublishAsync")]);
        await Assert.That(CallersIn(phone, ["PublishPermission..ctor"])).IsEquivalentTo([("PullRequestPublish", "PublishPermission..ctor")]);
        await Assert.That(CallersIn(phone, ["PublishPermission.TryUse"]).Except([("PublishPermission", "PublishPermission.TryUse")])).IsEquivalentTo([("SendStep", "PublishPermission.TryUse")]);
        await Assert.That(CallersIn(phone, ["PullRequestPublish.Tap"])).IsEmpty();
        await Assert.That(CallersIn(phone, ["PublishAskSheet..ctor"]).Select(c => c.Caller).Distinct().Except(["PublishAskSheet", "PhoneApp"])).IsEmpty();
    }

    [Test]
    public async Task The_shared_code_calls_only_reads_that_are_named()
    {
        var called = ClientMethodsIn(typeof(LoadPullRequests).Assembly.Location);
        await Assert.That(called.Except(Listed()).Except(_coreOnlyReads)).IsEmpty();
        // A line without a call is a line nobody checks.
        await Assert.That(_coreOnlyReads.Except(called)).IsEmpty();
        await Assert.That(Listed().Except(called).Except(ClientMethodsIn(typeof(PhoneRequests).Assembly.Location))).IsEmpty();
    }

    [Test]
    public async Task No_name_in_the_lists_is_a_write()
    {
        var names = Listed().Concat(_coreOnlyReads).Select(n => n[(n.IndexOf('.', StringComparison.Ordinal) + 1)..]);
        await Assert.That(names.Where(n => _writeVerbs.Any(v => n.StartsWith(v, StringComparison.Ordinal)))).IsEmpty();
    }

    [Test]
    public async Task Every_request_is_a_get_or_a_post_named_as_a_read()
    {
        await Assert.That(PhoneRequests.All.Where(r => r.Method != "GET").Select(r => r.Client).Distinct()).IsEquivalentTo(PhoneRequests.PostsThatRead);
        await Assert.That(PhoneRequests.All.Where(r => r.Method is not ("GET" or "POST"))).IsEmpty();
        await Assert.That(PhoneRequests.All.Where(r => r.Method == "POST").Select(r => r.Path))
            .IsEquivalentTo(["{name}/_apis/wit/wiql", "_apis/wit/workitemsbatch", "_apis/wit/workitemsbatch", "_apis/wit/workitemsbatch", "{name}/_apis/search/workitemsearchresults",
                "{name}/_apis/search/codesearchresults", "{name}/_apis/search/wikisearchresults", "{name}/_apis/git/repositories/{name}/commitsbatch", "{name}/_apis/git/repositories/{name}/commitsbatch",
                "{name}/_apis/wit/artifacturiquery"]);
    }

    /// <summary>The phone sends through the clients only: its own code never sends with an <see cref="HttpClient"/>.</summary>
    [Test]
    public async Task The_phones_code_sends_nothing_by_itself()
    {
        var used = MembersIn(typeof(PhoneRequests).Assembly.Location)
            .Where(m => m.Namespace.StartsWith("System.Net", StringComparison.Ordinal) || m.Namespace.StartsWith("Microsoft.Win32", StringComparison.Ordinal))
            .Where(m => !_messages.Contains(m.Type))
            .Select(m => $"{m.Type}.{m.Name}")
            .Distinct();
        await Assert.That(used).IsEquivalentTo(
        [
            // The one client, the handler under it that checks each request, and the network under that.
            "HttpClient..ctor", "HttpClient.set_DefaultRequestVersion", "HttpClient.set_DefaultVersionPolicy", "HttpClient.set_Timeout", "HttpMessageInvoker.Dispose",
            "DelegatingHandler..ctor", "DelegatingHandler.Send", "DelegatingHandler.SendAsync",
            "SocketsHttpHandler..ctor", "SocketsHttpHandler.set_AllowAutoRedirect", "SocketsHttpHandler.set_AutomaticDecompression",
            "SocketsHttpHandler.set_EnableMultipleHttp2Connections", "SocketsHttpHandler.set_PooledConnectionLifetime",
            // Whether GitHub answered at all when a look for a new version failed. It sends through UpdateClient in Core.
            "HttpRequestException.get_StatusCode",
            // What a write says it is, and whether one that failed had a connection.
            "HttpContentHeaders.get_ContentType", "MediaTypeHeaderValue.get_MediaType", "HttpRequestException.get_HttpRequestError",
        ]);
    }

    [Test]
    public async Task No_redirect_is_followed()
    {
        using var network = PhoneSession.Network();
        await Assert.That(network).IsTypeOf<SocketsHttpHandler>();
        await Assert.That(((SocketsHttpHandler)network).AllowAutoRedirect).IsFalse();
    }

    private static class AfterASwitch
    {
        internal static int Run(int which)
        {
            var number = 0;
            switch (which)
            {
                case 0: number = 11; break;
                case 1: number = 7; break;
                case 2: number = 5; break;
                case 3: number = 13; break;
                case 4: number = 2; break;
                case 5: number = 17; break;
                default: break;
            }

            return Called(number);
        }

        private static int Called(int number) => number + 1;
    }

    private static HashSet<string> Writes() => [.. PhoneWrites.All.Select(w => w.Request.Client)];

    private static HashSet<string> Listed() => [.. PhoneRequests.All.Select(r => r.Client)];

    private static HashSet<string> ClientMethodsIn(string assembly) =>
    [
        .. MembersIn(assembly)
            .Where(m => m.Assembly == _client.GetName().Name && IsMethod(m.Namespace, m.Type, m.Name))
            .Select(m => $"{m.Type}.{m.Name}")
            .Except(_notRequests),
    ];

    // By what the member is, not by what its type is called: a property and a constructor send nothing, nor does what a
    // record has by itself. Anything else counts, also of a type nobody thought of here.
    private static bool IsMethod(string space, string type, string name)
    {
        var declaring = _client.GetTypes().Single(t => t.Name == type && (t.Namespace ?? string.Empty) == space);
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return declaring.GetMethods(All).Any(m => m.Name == name
            && !m.IsSpecialName
            && m.GetCustomAttribute<CompilerGeneratedAttribute>() is null
            && m.GetBaseDefinition().DeclaringType != typeof(object));
    }

    // Which of the assembly's own outermost types name one of these members in their code, whatever for: a call or a delegate.
    private static List<(string Caller, string Called)> CallersIn(string assembly, IReadOnlyCollection<string> members)
    {
        using var file = new PEReader(File.OpenRead(assembly));
        var metadata = file.GetMetadataReader();
        var found = new List<(string, string)>();
        foreach (var method in metadata.MethodDefinitions.Select(metadata.GetMethodDefinition).Where(m => m.RelativeVirtualAddress != 0))
        {
            var code = file.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
            while (code.RemainingBytes > 0)
            {
                var first = code.ReadByte();
                var operation = _operations[first == 0xFE ? (short)(0xFE00 | code.ReadByte()) : first];
                if (operation.OperandType == OperandType.InlineSwitch)
                {
                    // Read before the place is: `code.Offset += 4 * code.ReadInt32()` would go on from before the number.
                    var targets = code.ReadInt32();
                    code.Offset += 4 * targets;
                }
                else if (operation.OperandType is OperandType.InlineMethod or OperandType.InlineTok)
                {
                    if (NameOf(MetadataTokens.EntityHandle(code.ReadInt32())) is { } name && members.Contains(name))
                    {
                        found.Add((Outermost(method.GetDeclaringType()), name));
                    }
                }
                else
                {
                    code.Offset += operation.OperandType switch
                    {
                        OperandType.InlineNone => 0,
                        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                        OperandType.InlineVar => 2,
                        OperandType.InlineI8 or OperandType.InlineR => 8,
                        _ => 4,
                    };
                }
            }
        }

        return found;

        string? NameOf(EntityHandle handle)
        {
            switch (handle.Kind)
            {
                case HandleKind.MethodSpecification:
                    return NameOf(metadata.GetMethodSpecification((MethodSpecificationHandle)handle).Method);
                case HandleKind.MethodDefinition:
                    var own = metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
                    return $"{metadata.GetString(metadata.GetTypeDefinition(own.GetDeclaringType()).Name)}.{metadata.GetString(own.Name)}";
                case HandleKind.MemberReference:
                    var other = metadata.GetMemberReference((MemberReferenceHandle)handle);
                    return other.Parent.Kind switch
                    {
                        HandleKind.TypeReference => $"{metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)other.Parent).Name)}.{metadata.GetString(other.Name)}",

                        // A generic class of this assembly names its own members so.
                        HandleKind.TypeSpecification => GenericOf((TypeSpecificationHandle)other.Parent) is { } generic ? $"{generic}.{metadata.GetString(other.Name)}" : null,
                        _ => null,
                    };
                default:
                    return null;
            }
        }

        string? GenericOf(TypeSpecificationHandle handle)
        {
            var signature = metadata.GetBlobReader(metadata.GetTypeSpecification(handle).Signature);
            if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
            {
                return null;
            }

            _ = signature.ReadCompressedInteger();
            return signature.ReadTypeHandle() is { Kind: HandleKind.TypeDefinition } own ? metadata.GetString(metadata.GetTypeDefinition((TypeDefinitionHandle)own).Name) : null;
        }

        string Outermost(TypeDefinitionHandle type)
        {
            while (metadata.GetTypeDefinition(type).GetDeclaringType() is { IsNil: false } outer)
            {
                type = outer;
            }

            return metadata.GetString(metadata.GetTypeDefinition(type).Name);
        }
    }

    // Every member of another assembly that code names is in this table, calls, delegates and lambdas alike.
    private static List<(string Assembly, string Namespace, string Type, string Name)> MembersIn(string assembly)
    {
        using var file = new PEReader(File.OpenRead(assembly));
        var metadata = file.GetMetadataReader();
        var members = new List<(string, string, string, string)>();
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (TypeOf(member.Parent) is { } handleOfType)
            {
                var type = metadata.GetTypeReference(handleOfType);

                // A type inside another has the outer one's place.
                var outer = type;
                while (outer.ResolutionScope.Kind == HandleKind.TypeReference)
                {
                    outer = metadata.GetTypeReference((TypeReferenceHandle)outer.ResolutionScope);
                }

                var from = outer.ResolutionScope.Kind == HandleKind.AssemblyReference
                    ? metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)outer.ResolutionScope).Name)
                    : string.Empty;
                members.Add((from, metadata.GetString(outer.Namespace), metadata.GetString(type.Name), metadata.GetString(member.Name)));
            }
        }

        return members;

        // A member of a generic type is of a type specification, which begins with the type itself.
        TypeReferenceHandle? TypeOf(EntityHandle parent)
        {
            if (parent.Kind == HandleKind.TypeReference)
            {
                return (TypeReferenceHandle)parent;
            }

            if (parent.Kind != HandleKind.TypeSpecification)
            {
                return null;
            }

            var signature = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
            if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
            {
                return null;
            }

            signature.ReadByte();
            return signature.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type ? (TypeReferenceHandle)type : null;
        }
    }
}
