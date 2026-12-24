using System.Net;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class GitClientTests
{
    private static readonly Guid _me = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001");
    private static readonly Guid _projectId = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000101");
    private static readonly Guid _repositoryId = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000501");
    private static readonly string[] _backendTags = ["Backend:True", "Old tag:False"];
    private static readonly string[] _repositoryDefaults = ["orders-api:refs/heads/develop", "empty-repo:"];
    private static readonly string[] _frontendTags = ["Frontend:True", "Old:False"];

    [Test]
    public async Task A_comment_is_never_sent_again_by_the_client()
    {
        // 503 with Retry-After: other requests are sent again, but this one may have been carried out.
        foreach (var reply in new[] { true, false })
        {
            var ado = new TestAdo();
            ado.Handler.Respond(HttpStatusCode.ServiceUnavailable, configure: r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1)));
            var git = new GitClient(ado.Http);
            await Assert.That(async () =>
            {
                if (reply)
                {
                    await git.AddCommentAsync("Sample Project", _repositoryId, 1, 2, "Hello");
                }
                else
                {
                    await git.CreateThreadAsync("Sample Project", _repositoryId, 1, GitClient.NewThreadBody("Hello"));
                }
            }).Throws<AdoApiException>();
            await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Post);
        }
    }

    [Test]
    public async Task ListActivePullRequests_searches_the_project_by_creator_with_top_and_skip()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequests.json");

        await ToListAsync(new GitClient(ado.Http).ListActivePullRequestsAsync("Sample Project", creatorId: _me));

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/pullrequests"
            + "?searchCriteria.status=active&searchCriteria.creatorId=0a1b2c3d-0000-4000-8000-000000000001"
            + "&$top=100&$skip=0&api-version=7.1");
    }

    [Test]
    public async Task ListAbandonedPullRequests_asks_for_abandoned_ones_closed_after_a_time_by_creator()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequests.json");

        await ToListAsync(new GitClient(ado.Http).ListAbandonedPullRequestsAsync(
            "Sample Project", new DateTimeOffset(2026, 11, 18, 10, 30, 0, TimeSpan.FromHours(1)), creatorId: _me));

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/pullrequests"
            + "?searchCriteria.status=abandoned&searchCriteria.minTime=2026-11-18T09%3A30%3A00Z&searchCriteria.queryTimeRangeType=closed"
            + "&searchCriteria.creatorId=0a1b2c3d-0000-4000-8000-000000000001&$top=100&$skip=0&api-version=7.1");
    }

    [Test]
    public async Task ListAbandonedPullRequests_of_the_whole_project_names_no_person()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequests.json");

        await ToListAsync(new GitClient(ado.Http).ListAbandonedPullRequestsAsync("Sample Project", DateTimeOffset.UnixEpoch));

        await Assert.That(ado.SingleRequest.Uri.Query).DoesNotContain("creatorId");
        await Assert.That(ado.SingleRequest.Uri.Query).DoesNotContain("reviewerId");
        await Assert.That(ado.SingleRequest.Uri.Query).Contains("searchCriteria.status=abandoned");
    }

    [Test]
    public async Task ListActivePullRequests_by_reviewer_pages_until_a_short_page()
    {
        var ado = new TestAdo();
        var full = "{ \"count\": 100, \"value\": [" + string.Join(',', Enumerable.Range(1, 100).Select(i => $"{{ \"pullRequestId\": {i} }}")) + "] }";
        ado.Handler.RespondJson(full).RespondFixture("pullrequests.json");

        var all = await ToListAsync(new GitClient(ado.Http).ListActivePullRequestsAsync("Åland", reviewerId: _me));

        await Assert.That(all.Count).IsEqualTo(102);
        await Assert.That(ado.Handler.Requests[0].Uri.Query).Contains("searchCriteria.reviewerId=0a1b2c3d-0000-4000-8000-000000000001");
        await Assert.That(ado.Handler.Requests[0].Uri.Query).DoesNotContain("creatorId");
        await Assert.That(ado.Handler.Requests[0].Uri.AbsolutePath).IsEqualTo("/contoso-test/%C3%85land/_apis/git/pullrequests");
        await Assert.That(ado.Handler.Requests[1].Uri.Query).Contains("$skip=100");
    }

    [Test]
    public async Task ListActivePullRequests_maps_the_fields_the_rows_need()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequests.json");

        var prs = await ToListAsync(new GitClient(ado.Http).ListActivePullRequestsAsync("Sample Project", creatorId: _me));

        var pr = prs[0];
        await Assert.That(pr.PullRequestId).IsEqualTo(4821);
        await Assert.That(pr.Title).IsEqualTo("Add retry budget to the export worker");
        await Assert.That(pr.Status).IsEqualTo(PullRequestStatus.Active);
        await Assert.That(pr.IsDraft).IsFalse();
        await Assert.That(pr.CreatedBy!.DisplayName).IsEqualTo("Noor Sample");
        await Assert.That(pr.CreationDate).IsEqualTo(new DateTimeOffset(2026, 12, 14, 7, 0, 0, TimeSpan.Zero));
        await Assert.That(pr.SourceRefName).IsEqualTo("refs/heads/feature/export-retry");
        await Assert.That(pr.MergeStatus).IsEqualTo(PullRequestMergeStatus.Succeeded);
        await Assert.That(pr.Repository!.Id).IsEqualTo(_repositoryId);
        await Assert.That(pr.Repository.Name).IsEqualTo("orders-api");
        await Assert.That(pr.Repository.Project!.Id).IsEqualTo(_projectId);
        await Assert.That(pr.Reviewers!.Count).IsEqualTo(3);
        await Assert.That(pr.Reviewers[0].IsRequired).IsTrue();
        await Assert.That(pr.Reviewers[1].Vote).IsEqualTo(10);
        await Assert.That(pr.Reviewers[2].IsContainer).IsTrue();
        await Assert.That(pr.Reviewers[2].Vote).IsEqualTo(-5);
        await Assert.That(pr.AutoCompleteSetBy!.Id).IsEqualTo("0a1b2c3d-0000-4000-8000-000000000011");
        await Assert.That(pr.CompletionOptions!.MergeStrategy).IsEqualTo(PullRequestMergeStrategy.Squash);
        await Assert.That(pr.Labels!.Select(l => $"{l.Name}:{l.Active}")).IsEquivalentTo(_backendTags);

        // Numbers instead of names, a date without an offset, no auto-complete.
        var draft = prs[1];
        await Assert.That(draft.IsDraft).IsTrue();
        await Assert.That(draft.Status).IsEqualTo(PullRequestStatus.Active);
        await Assert.That(draft.MergeStatus).IsEqualTo(PullRequestMergeStatus.Conflicts);
        await Assert.That(draft.CreationDate).IsEqualTo(new DateTimeOffset(2026, 12, 12, 10, 30, 0, TimeSpan.Zero));
        await Assert.That(draft.AutoCompleteSetBy).IsNull();
        await Assert.That(draft.Repository!.Project).IsNull();
        await Assert.That(draft.Labels).IsNull();
    }

    [Test]
    public async Task ListRepositories_reads_each_default_branch()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":2,"value":[{"id":"0a1b2c3d-0000-4000-8000-000000000501","name":"orders-api","defaultBranch":"refs/heads/develop"},{"id":"0a1b2c3d-0000-4000-8000-000000000502","name":"empty-repo"}]}""");

        var repositories = await new GitClient(ado.Http).ListRepositoriesAsync("Sample Project");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories?api-version=7.1");
        await Assert.That(repositories.Select(r => $"{r.Name}:{r.DefaultBranch}")).IsEquivalentTo(_repositoryDefaults);
    }

    [Test]
    public async Task ListLabels_reads_one_pull_requests_tags()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":2,"value":[{"id":"0a1b2c3d-0000-4000-8000-000000000901","name":"Frontend","active":true,"url":"https://dev.azure.com/contoso-test/_apis/tags/1"},{"name":"Old","active":false}]}""");

        var labels = await new GitClient(ado.Http).ListLabelsAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501/pullRequests/4821/labels?api-version=7.1");
        await Assert.That(labels.Select(l => $"{l.Name}:{l.Active}")).IsEquivalentTo(_frontendTags);
    }

    [Test]
    public async Task AddLabel_posts_the_name_to_the_pull_requests_labels()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"id":"0a1b2c3d-0000-4000-8000-000000000920","name":"express","active":true}""");

        var label = await new GitClient(ado.Http).AddLabelAsync("Sample Project", _repositoryId, 4821, "  express ");

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501/pullRequests/4821/labels?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo("""{"name":"express"}""");
        await Assert.That(label.Name).IsEqualTo("express");
    }

    [Test]
    public async Task RemoveLabel_deletes_it_by_its_escaped_name()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("{}");

        await new GitClient(ado.Http).RemoveLabelAsync("Sample Project", _repositoryId, 4821, "queue priority/1");

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Delete);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501/pullRequests/4821/labels/queue%20priority%2F1?api-version=7.1");
    }

    [Test]
    public async Task LikeComment_posts_to_the_comments_likes_without_a_body()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("{}");

        await new GitClient(ado.Http).LikeCommentAsync("Sample Project", _repositoryId, 4821, 9, 2);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501/pullRequests/4821/threads/9/comments/2/likes?api-version=7.1");
        await Assert.That(request.Body ?? string.Empty).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task UnlikeComment_deletes_the_comments_likes()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("{}");

        await new GitClient(ado.Http).UnlikeCommentAsync("Sample Project", _repositoryId, 4821, 9, 2);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Delete);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501/pullRequests/4821/threads/9/comments/2/likes?api-version=7.1");
    }

    [Test]
    public async Task A_comment_s_likes_are_read_and_missing_or_null_reads_as_none()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            {"count":1,"value":[{"id":3,"status":"active","isDeleted":false,"comments":[
              {"id":1,"commentType":"text","isDeleted":false,"content":"a","usersLiked":[{"id":"5a3c1e00-0000-4000-8000-000000000011","displayName":"Noor Sample"},{"id":"5a3c1e00-0000-4000-8000-000000000001","displayName":"Alex Example"}]},
              {"id":2,"commentType":"text","isDeleted":false,"content":"b","usersLiked":null},
              {"id":3,"commentType":"text","isDeleted":false,"content":"c"},
              {"id":4,"commentType":"text","isDeleted":false,"content":"d","usersLiked":[]}]}]}
            """);

        var thread = (await new GitClient(ado.Http).ListThreadsAsync("Sample Project", _repositoryId, 4821)).Single();

        var comments = thread.Comments!;
        await Assert.That(comments[0].UsersLiked!.Select(p => p!.DisplayName ?? string.Empty)).IsEquivalentTo(["Noor Sample", "Alex Example"]);
        await Assert.That(comments[1].UsersLiked).IsNull();
        await Assert.That(comments[2].UsersLiked).IsNull();
        await Assert.That(comments[3].UsersLiked!.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task A_blank_label_name_is_refused(string name)
    {
        await Assert.That(() => GitClient.LabelBody(name)).Throws<ArgumentException>();
    }

    [Test]
    public async Task GetPullRequest_reads_one_by_id_in_the_project()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequest.json");

        var pr = await new GitClient(ado.Http).GetPullRequestAsync("Sample Project", 4821);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/pullrequests/4821?api-version=7.1");
        await Assert.That(pr.Description).Contains("retry budget per job");
    }

    [Test]
    public async Task ListReviewers_reads_votes()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("reviewers.json");

        var reviewers = await new GitClient(ado.Http).ListReviewersAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501/pullRequests/4821/reviewers?api-version=7.1");
        await Assert.That(reviewers.Select(r => r.Vote)).IsEquivalentTo([5, -10], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task ListThreads_maps_status_comment_type_and_the_system_property()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("threads.json");

        var threads = await new GitClient(ado.Http).ListThreadsAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(ado.SingleRequest.Uri.AbsolutePath).EndsWith("/pullRequests/4821/threads");
        await Assert.That(threads[0].Status).IsEqualTo(CommentThreadStatus.Active);
        await Assert.That(threads[0].Comments![0].CommentType).IsEqualTo(CommentType.Text);
        await Assert.That(threads[1].Status).IsEqualTo(CommentThreadStatus.Unknown);
        await Assert.That(threads[1].Comments![0].CommentType).IsEqualTo(CommentType.System);
        await Assert.That(threads[1].Properties!.CodeReviewThreadType!.Value).IsEqualTo("VoteUpdate");
        await Assert.That(threads[2].Status).IsEqualTo(CommentThreadStatus.Pending);
        await Assert.That(threads[2].Properties).IsNull();
    }

    [Test]
    public async Task ListStatuses_maps_context_and_state()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("statuses.json");

        var statuses = await new GitClient(ado.Http).ListStatusesAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(ado.SingleRequest.Uri.AbsolutePath).EndsWith("/pullRequests/4821/statuses");
        await Assert.That(statuses[1].Id).IsEqualTo(2);
        await Assert.That(statuses[1].State).IsEqualTo(GitStatusState.Succeeded);
        await Assert.That(statuses[1].Context!.Genre).IsEqualTo("release-train");
        await Assert.That(statuses[1].Context!.Name).IsEqualTo("position");
        await Assert.That(statuses[0].State).IsEqualTo(GitStatusState.Pending);
    }

    [Test]
    public async Task RequeuePolicyEvaluation_patches_the_evaluation_with_the_preview_version_and_no_body()
    {
        // Microsoft Learn, Evaluations - Requeue Policy Evaluation (7.1): PATCH with URI parameters only, no request body.
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "evaluationId": "5a3c1e00-0000-4000-8000-000048090001", "status": "queued" }""");
        var id = Guid.Parse("5a3c1e00-0000-4000-8000-000048090001");
        var call = GitClient.RequeuePolicyEvaluation("Sample Project", id);

        await new GitClient(ado.Http).RequeuePolicyEvaluationAsync(call);

        var request = ado.SingleRequest;
        await Assert.That(call).IsEqualTo(new PolicyEvaluationRequeue("Sample%20Project/_apis/policy/evaluations/5a3c1e00-0000-4000-8000-000048090001", "7.1-preview.1"));
        await Assert.That(request.Method.Method).IsEqualTo(PolicyEvaluationRequeue.Method);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/policy/evaluations/5a3c1e00-0000-4000-8000-000048090001?api-version=7.1-preview.1");
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(ado.Http.BuildUri(call.Path, apiVersion: call.ApiVersion).AbsoluteUri);
        await Assert.That(request.Body).IsNull();
        await Assert.That(request.ContentType).IsNull();
        await Assert.That(request.AuthScheme).IsEqualTo("Basic");
    }

    [Test]
    [Arguments(HttpStatusCode.OK, "")]
    [Arguments(HttpStatusCode.NoContent, null)]
    [Arguments(HttpStatusCode.OK, "[]")]
    [Arguments(HttpStatusCode.OK, "not json at all")]
    public async Task RequeuePolicyEvaluation_does_not_read_the_answer_so_any_success_is_a_success(HttpStatusCode status, string? body)
    {
        // The answer's shape is not verified against Azure DevOps: parsing it could turn a queued build into a failure.
        var ado = new TestAdo();
        ado.Handler.Respond(status, body);

        await new GitClient(ado.Http).RequeuePolicyEvaluationAsync(GitClient.RequeuePolicyEvaluation("Sample Project", Guid.NewGuid()));

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Patch);
    }

    [Test]
    public async Task ListPolicyEvaluations_uses_the_artifact_id_and_the_preview_version()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("policy-evaluations.json");

        var evaluations = await new GitClient(ado.Http).ListPolicyEvaluationsAsync("Sample Project", _projectId, 4821);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/policy/evaluations"
            + "?artifactId=vstfs%3A%2F%2F%2FCodeReview%2FCodeReviewId%2F0a1b2c3d-0000-4000-8000-000000000101%2F4821"
            + "&api-version=7.1-preview.1");
        await Assert.That(evaluations[0].Status).IsEqualTo(PolicyEvaluationStatus.Running);
        await Assert.That(evaluations[0].Configuration!.Type!.Id).IsEqualTo(PolicyTypes.Build);
        await Assert.That(evaluations[0].Configuration!.Settings!.DisplayName).IsEqualTo("orders-api CI");
        await Assert.That(evaluations[0].Configuration!.IsBlocking).IsTrue();
        await Assert.That(evaluations[1].Status).IsEqualTo(PolicyEvaluationStatus.Rejected);
        await Assert.That(evaluations[1].Configuration!.Type!.Id).IsEqualTo(PolicyTypes.MinimumReviewers);
        await Assert.That(evaluations[1].Configuration!.Settings!.DisplayName).IsNull();

        // A build policy's context: its run and whether it expired (the fields' names are assumed, see quirks.md); a
        // policy without one reads null.
        await Assert.That(evaluations[0].BuildContext!.BuildId).IsEqualTo(7342);
        await Assert.That(evaluations[0].BuildContext!.IsExpired).IsFalse();
        await Assert.That(evaluations[1].BuildContext).IsNull();
        await Assert.That(evaluations[0].BuildContext!.BuildIsNotCurrent).IsFalse();
    }

    [Test]
    public async Task One_odd_context_does_not_cost_the_other_evaluations()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            { "count": 3, "value": [
              { "evaluationId": "0a1b2c3d-0000-4000-8000-000000000701", "status": "rejected", "context": { "buildId": { "nested": true }, "isExpired": "soon" } },
              { "evaluationId": "0a1b2c3d-0000-4000-8000-000000000702", "status": "approved", "context": { "buildId": 7343, "buildIsNotCurrent": true } },
              { "evaluationId": "0a1b2c3d-0000-4000-8000-000000000703", "status": "running", "context": [ "not", "an", "object" ] } ] }
            """);

        var evaluations = await new GitClient(ado.Http).ListPolicyEvaluationsAsync("Sample Project", _projectId, 4821);

        await Assert.That(evaluations.Select(e => e.Status)).IsEquivalentTo(
            [PolicyEvaluationStatus.Rejected, PolicyEvaluationStatus.Approved, PolicyEvaluationStatus.Running], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(evaluations[0].BuildContext).IsEqualTo(new PolicyEvaluationContext(null, null, null));
        await Assert.That(evaluations[1].BuildContext).IsEqualTo(new PolicyEvaluationContext(7343, null, true));
        await Assert.That(evaluations[2].BuildContext).IsNull();
    }

    [Test]
    [Arguments("{ \"buildId\": \"7342\", \"isExpired\": true }", 7342, true)]
    [Arguments("{ \"something\": [1, 2], \"buildId\": null }", null, null)]
    [Arguments("{ }", null, null)]
    [Arguments("{ \"buildId\": { \"id\": 7342 }, \"isExpired\": \"true\" }", null, true)]
    [Arguments("{ \"buildId\": \"run-7342\", \"isExpired\": \"maybe\" }", null, null)]
    [Arguments("{ \"buildId\": 99999999999, \"isExpired\": 1 }", null, null)]
    [Arguments("{ \"buildId\": 7342.5, \"isExpired\": [true] }", null, null)]
    [Arguments("{ \"buildId\": -4, \"isExpired\": false }", null, false)]
    [Arguments("[ 7342 ]", null, null)]
    [Arguments("\"7342\"", null, null)]
    public async Task A_policy_evaluation_s_context_reads_what_it_has_and_ignores_the_rest(string context, int? buildId, bool? expired)
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson($$"""{ "count": 1, "value": [ { "evaluationId": "0a1b2c3d-0000-4000-8000-000000000701", "status": "queued", "context": {{context}} } ] }""");

        var evaluation = (await new GitClient(ado.Http).ListPolicyEvaluationsAsync("Sample Project", _projectId, 4821)).Single();

        // An odd shape never fails the read (the pull request keeps its checks and review state): that field reads null.
        await Assert.That(evaluation.Status).IsEqualTo(PolicyEvaluationStatus.Queued);
        await Assert.That(evaluation.BuildContext?.BuildId).IsEqualTo(buildId);
        await Assert.That(evaluation.BuildContext?.IsExpired).IsEqualTo(expired);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task SetReviewerFlag_patches_only_the_flag_of_my_reviewer_entry(bool flagged)
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson($$"""{ "id": "0a1b2c3d-0000-4000-8000-000000000001", "vote": 10, "isFlagged": {{(flagged ? "true" : "false")}} }""");

        var result = await new GitClient(ado.Http).SetReviewerFlagAsync("Sample Project", _repositoryId, 4821, _me, flagged);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501"
            + "/pullRequests/4821/reviewers/0a1b2c3d-0000-4000-8000-000000000001?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo(flagged ? """{"isFlagged":true}""" : """{"isFlagged":false}""");
        await Assert.That(result.IsFlagged).IsEqualTo(flagged);
        await Assert.That(result.Vote).IsEqualTo(10);
    }

    [Test]
    public async Task AddFlaggedReviewer_puts_no_vote_and_the_flag_and_leaves_required_out()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "id": "0a1b2c3d-0000-4000-8000-000000000001", "vote": 0, "isFlagged": true }""");

        var result = await new GitClient(ado.Http).AddFlaggedReviewerAsync("Sample Project", _repositoryId, 4821, _me);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Put);
        await Assert.That(request.Uri.AbsolutePath).EndsWith("/pullRequests/4821/reviewers/0a1b2c3d-0000-4000-8000-000000000001");
        await Assert.That(request.Body).IsEqualTo("""{"vote":0,"isFlagged":true}""");
        await Assert.That(result.IsFlagged).IsTrue();
    }

    [Test]
    public async Task A_reviewer_without_isFlagged_reads_unflagged()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": 1, "value": [ { "id": "0a1b2c3d-0000-4000-8000-000000000001", "vote": 0 } ] }""");

        var reviewers = await new GitClient(ado.Http).ListReviewersAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(reviewers.Single().IsFlagged).IsNull();
    }

    [Test]
    [Arguments(10)]
    [Arguments(5)]
    [Arguments(0)]
    [Arguments(-5)]
    [Arguments(-10)]
    public async Task SetVote_puts_the_vote_on_my_reviewer_entry(int vote)
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson($$"""{ "id": "0a1b2c3d-0000-4000-8000-000000000001", "vote": {{vote}} }""");

        var result = await new GitClient(ado.Http).SetVoteAsync("Sample Project", _repositoryId, 4821, _me, vote);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Put);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501"
            + "/pullRequests/4821/reviewers/0a1b2c3d-0000-4000-8000-000000000001?api-version=7.1");
        await Assert.That(request.ContentType).IsEqualTo("application/json");
        await Assert.That(request.Body).IsEqualTo($$"""{"vote":{{vote}}}""");
        await Assert.That(result.Vote).IsEqualTo(vote);
    }

    [Test]
    public async Task SetAutoComplete_patches_who_set_it_and_the_completion_options()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequest.json");

        await new GitClient(ado.Http).SetAutoCompleteAsync(
            "Sample Project",
            _repositoryId,
            4821,
            _me,
            new GitPullRequestCompletionOptions(PullRequestMergeStrategy.Squash, DeleteSourceBranch: true, TransitionWorkItems: true));

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0a1b2c3d-0000-4000-8000-000000000501/pullRequests/4821?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo(
            """{"autoCompleteSetBy":{"id":"0a1b2c3d-0000-4000-8000-000000000001"},"completionOptions":{"mergeStrategy":"squash","deleteSourceBranch":true,"transitionWorkItems":true}}""");
    }

    [Test]
    public async Task CancelAutoComplete_patches_the_empty_id_and_no_options()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequest.json");

        await new GitClient(ado.Http).CancelAutoCompleteAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(ado.SingleRequest.Body).IsEqualTo("""{"autoCompleteSetBy":{"id":"00000000-0000-0000-0000-000000000000"}}""");
    }

    [Test]
    [Arguments(false, """{"isDraft":false}""")]
    [Arguments(true, """{"isDraft":true}""")]
    public async Task SetDraft_patches_isDraft_only(bool isDraft, string body)
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequest.json");

        await new GitClient(ado.Http).SetDraftAsync("Sample Project", _repositoryId, 4821, isDraft);

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(ado.SingleRequest.Uri.AbsolutePath)
            .IsEqualTo($"/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/pullRequests/4821");
        await Assert.That(ado.SingleRequest.Body).IsEqualTo(body);
    }

    [Test]
    public async Task Reactivate_patches_the_status_only()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pullrequest.json");

        await new GitClient(ado.Http).ReactivateAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(ado.SingleRequest.Uri.AbsolutePath)
            .IsEqualTo($"/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/pullRequests/4821");
        await Assert.That(ado.SingleRequest.Body).IsEqualTo("""{"status":"active"}""");
    }

    [Test]
    public async Task ListThreads_maps_the_file_line_and_each_comment()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            { "count": 1, "value": [ {
              "id": 7, "status": "fixed", "isDeleted": false, "lastUpdatedDate": "2026-12-14T08:00:00Z",
              "threadContext": { "filePath": "/src/Export/RetryBudget.cs", "rightFileStart": { "line": 42, "offset": 1 } },
              "comments": [
                { "id": 1, "parentCommentId": 0, "content": "Use `TimeProvider`.", "commentType": "text",
                  "author": { "displayName": "Ivo Sample" }, "publishedDate": "2026-12-14T07:30:00Z" },
                { "id": 2, "parentCommentId": 1, "content": "", "commentType": 1, "isDeleted": true }
              ] } ] }
            """);

        var thread = (await new GitClient(ado.Http).ListThreadsAsync("Sample Project", _repositoryId, 4821)).Single();

        await Assert.That(thread.Status).IsEqualTo(CommentThreadStatus.Fixed);
        await Assert.That(thread.ThreadContext!.FilePath).IsEqualTo("/src/Export/RetryBudget.cs");
        await Assert.That(thread.ThreadContext.RightFileStart!.Line).IsEqualTo(42);
        await Assert.That(thread.Comments![0].Content).IsEqualTo("Use `TimeProvider`.");
        await Assert.That(thread.Comments[0].PublishedDate).IsEqualTo(new DateTimeOffset(2026, 12, 14, 7, 30, 0, TimeSpan.Zero));
        await Assert.That(thread.Comments[1].ParentCommentId).IsEqualTo(1);
        await Assert.That(thread.Comments[1].IsDeleted).IsTrue();
    }

    [Test]
    public async Task ListThreads_tracked_to_an_iteration_sends_iteration_and_no_base_iteration()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("threads.json");

        await new GitClient(ado.Http).ListThreadsAsync("Sample Project", _repositoryId, 4821, 9);

        var query = Uri.UnescapeDataString(ado.SingleRequest.Uri.Query);
        await Assert.That(ado.SingleRequest.Uri.AbsolutePath).EndsWith("/pullRequests/4821/threads");
        await Assert.That(query).Contains("$iteration=9");
        await Assert.That(query).DoesNotContain("baseIteration");
    }

    [Test]
    public async Task ListThreads_without_an_iteration_sends_none()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("threads.json");

        await new GitClient(ado.Http).ListThreadsAsync("Sample Project", _repositoryId, 4821, 0);

        await Assert.That(ado.SingleRequest.Uri.Query).DoesNotContain("iteration");
        await Assert.That(() => new GitClient(ado.Http).ListThreadsAsync("Sample Project", _repositoryId, 4821, -1)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task ListCommits_asks_for_one_page_of_top_and_maps_author_and_message()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            { "count": 1, "value": [ { "commitId": "9f3e2a1b0c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f", "comment": "Add the retry budget\n\nDetails",
              "author": { "name": "Noor Sample", "date": "2026-12-13T16:00:00Z" }, "committer": { "name": "Noor Sample", "date": "2026-12-13T16:05:00Z" } } ] }
            """);

        var commits = await new GitClient(ado.Http).ListCommitsAsync("Sample Project", _repositoryId, 4821, 100);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/pullRequests/4821/commits?$top=100&api-version=7.1");
        await Assert.That(commits[0].CommitId).IsEqualTo("9f3e2a1b0c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f");
        await Assert.That(commits[0].Comment).IsEqualTo("Add the retry budget\n\nDetails");
        await Assert.That(commits[0].Author!.Name).IsEqualTo("Noor Sample");
        await Assert.That(commits[0].Committer!.Date).IsEqualTo(new DateTimeOffset(2026, 12, 13, 16, 5, 0, TimeSpan.Zero));
    }

    [Test]
    public async Task ListIterations_asks_without_commits()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": 2, "value": [ { "id": 1, "description": "First" }, { "id": 2 } ] }""");

        var iterations = await new GitClient(ado.Http).ListIterationsAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/pullRequests/4821/iterations?includeCommits=false&api-version=7.1");
        await Assert.That(iterations.Select(i => i.Id)).IsEquivalentTo([1, 2]);
    }

    [Test]
    public async Task GetIterationChanges_reads_paths_flags_renames_and_the_next_page()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            { "changeEntries": [
                { "changeId": 1, "item": { "path": "/src/Retry.cs", "objectId": "aa" }, "changeType": "edit" },
                { "changeId": 2, "item": { "path": "/src/New.cs" }, "changeType": "edit, rename", "originalPath": "/src/Old.cs" },
                { "changeId": 3, "item": { "path": "/src", "isFolder": true }, "changeType": "edit" },
                { "changeId": 4, "item": { "path": "/src/Gone.cs" }, "changeType": 16 },
                { "changeId": 5, "item": { "path": "/src/Odd.cs" }, "changeType": "add, somethingNew" }
              ], "nextSkip": 5, "nextTop": 5 }
            """);

        var changes = await new GitClient(ado.Http).GetIterationChangesAsync("Sample Project", _repositoryId, 4821, 3, top: 1000);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/pullRequests/4821/iterations/3/changes?$top=1000&api-version=7.1");
        var entries = changes.ChangeEntries!;
        await Assert.That(entries[0].ChangeType).IsEqualTo(VersionControlChangeType.Edit);
        await Assert.That(entries[1].ChangeType).IsEqualTo(VersionControlChangeType.Edit | VersionControlChangeType.Rename);
        await Assert.That(entries[1].OriginalPath).IsEqualTo("/src/Old.cs");
        await Assert.That(entries[2].Item!.IsFolder).IsTrue();
        await Assert.That(entries[3].ChangeType).IsEqualTo(VersionControlChangeType.Delete);
        await Assert.That(entries[4].ChangeType).IsEqualTo(VersionControlChangeType.Add);
        await Assert.That(changes.NextSkip).IsEqualTo(5);
    }

    [Test]
    public async Task ListWorkItemRefs_reads_the_ids()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": 2, "value": [ { "id": "4101", "url": "https://dev.azure.com/contoso-test/_apis/wit/workItems/4101" }, { "id": "4102" } ] }""");

        var refs = await new GitClient(ado.Http).ListWorkItemRefsAsync("Sample Project", _repositoryId, 4821);

        await Assert.That(ado.SingleRequest.Uri.AbsolutePath)
            .IsEqualTo($"/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/pullRequests/4821/workitems");
        await Assert.That(refs.Select(r => r.Id!)).IsEquivalentTo(["4101", "4102"]);
    }

    [Test]
    public async Task AddComment_posts_a_text_reply_to_the_first_comment()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "id": 5, "content": "Done." }""");

        await new GitClient(ado.Http).AddCommentAsync("Sample Project", _repositoryId, 4821, 7, "Done.\n\n- one");

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(ado.SingleRequest.Uri.AbsolutePath)
            .IsEqualTo($"/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/pullRequests/4821/threads/7/comments");
        await Assert.That(ado.SingleRequest.Body).IsEqualTo("""{"parentCommentId":1,"content":"Done.\n\n- one","commentType":1}""");
    }

    [Test]
    public async Task CreateThread_posts_one_text_comment_as_an_active_thread()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "id": 12, "status": "active" }""");

        var thread = await new GitClient(ado.Http).CreateThreadAsync("Sample Project", _repositoryId, 4821, "Looks good.");

        await Assert.That(thread.Id).IsEqualTo(12);
        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(ado.SingleRequest.Uri.AbsolutePath).EndsWith("/pullRequests/4821/threads");
        await Assert.That(ado.SingleRequest.Body)
            .IsEqualTo("""{"comments":[{"parentCommentId":0,"content":"Looks good.","commentType":1}],"status":1}""");
    }

    [Test]
    [Arguments(true, 12, 1, 12, 9, """{"filePath":"/src/Retry.cs","rightFileStart":{"line":12,"offset":1},"rightFileEnd":{"line":12,"offset":9}}""")]
    [Arguments(false, 30, 1, 30, 14, """{"filePath":"/src/Retry.cs","leftFileStart":{"line":30,"offset":1},"leftFileEnd":{"line":30,"offset":14}}""")]
    [Arguments(true, 40, 5, 42, 13, """{"filePath":"/src/Retry.cs","rightFileStart":{"line":40,"offset":5},"rightFileEnd":{"line":42,"offset":13}}""")]
    public async Task A_line_thread_carries_its_side_lines_and_iterations(bool right, int startLine, int startOffset, int endLine, int endOffset, string context)
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "id": 13, "status": "active" }""");
        var body = GitClient.LineThreadBody("Why?", "/src/Retry.cs", right, (startLine, startOffset), (endLine, endOffset), 7, 1, 3);

        await new GitClient(ado.Http).CreateThreadAsync("Sample Project", _repositoryId, 4821, body);

        await Assert.That(ado.SingleRequest.Body).IsEqualTo(
            """{"comments":[{"parentCommentId":0,"content":"Why?","commentType":1}],"status":1,"threadContext":""" + context
            + ""","pullRequestThreadContext":{"changeTrackingId":7,"iterationContext":{"firstComparingIteration":1,"secondComparingIteration":3}}}""");
    }

    [Test]
    public async Task A_line_thread_refuses_lines_that_cannot_be()
    {
        await Assert.That(() => GitClient.LineThreadBody("x", "/a.cs", true, (0, 1), (1, 1), 1, 1, 2)).Throws<ArgumentException>();
        await Assert.That(() => GitClient.LineThreadBody("x", "/a.cs", true, (3, 1), (2, 1), 1, 1, 2)).Throws<ArgumentException>();
    }

    [Test]
    public async Task A_tracked_threads_criteria_are_read()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            {"count":1,"value":[{"id":4,"status":"active","comments":[],
              "threadContext":{"filePath":"/src/Retry.cs","rightFileStart":{"line":36,"offset":1},"rightFileEnd":{"line":36,"offset":4}},
              "pullRequestThreadContext":{"changeTrackingId":2,"iterationContext":{"firstComparingIteration":1,"secondComparingIteration":1},
                "trackingCriteria":{"firstComparingIteration":1,"secondComparingIteration":3,"origFilePath":"/src/Retry.cs","origRightFileStart":{"line":30,"offset":1}}}}]}
            """);

        var thread = (await new GitClient(ado.Http).ListThreadsAsync("Sample Project", _repositoryId, 4821)).Single();

        var context = thread.PullRequestThreadContext!;
        await Assert.That(context.ChangeTrackingId).IsEqualTo(2);
        await Assert.That(context.IterationContext!.SecondComparingIteration).IsEqualTo(1);
        await Assert.That(context.TrackingCriteria!.SecondComparingIteration).IsEqualTo(3);
        await Assert.That(context.TrackingCriteria.OrigRightFileStart!.Line).IsEqualTo(30);
        await Assert.That(thread.ThreadContext!.RightFileEnd!.Offset).IsEqualTo(4);
    }

    [Test]
    [Arguments(CommentThreadStatus.Fixed, """{"status":2}""")]
    [Arguments(CommentThreadStatus.Active, """{"status":1}""")]
    public async Task SetThreadStatus_patches_the_status_only(CommentThreadStatus status, string body)
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "id": 7 }""");

        await new GitClient(ado.Http).SetThreadStatusAsync("Sample Project", _repositoryId, 4821, 7, status);

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(ado.SingleRequest.Uri.AbsolutePath).EndsWith("/pullRequests/4821/threads/7");
        await Assert.That(ado.SingleRequest.Body).IsEqualTo(body);
    }

    private static async Task<List<T>> ToListAsync<T>(IAsyncEnumerable<T> items)
    {
        var list = new List<T>();
        await foreach (var item in items)
        {
            list.Add(item);
        }

        return list;
    }
}
