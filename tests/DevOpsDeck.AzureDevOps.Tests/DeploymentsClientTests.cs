using System.Net;
using System.Text.Json;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>The calls the Deployments and Releases pages read and send: URLs, bodies and mapping.</summary>
public class DeploymentsClientTests
{
    private const string Base = "https://dev.azure.com/contoso-test/Sample%20Project/_apis/";
    private const string Commit = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string OlderCommit = "0f1e2d3c4b5a69788796a5b4c3d2e1f0a9b8c7d6";
    private static readonly Guid _project = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
    private static readonly Guid _repository = Guid.Parse("5a3c1e00-0000-4000-8000-000000000201");

    // Builds by definition and tag

    [Test]
    public async Task ListDefinitionRuns_sends_the_pipelines_sorted_the_tag_and_the_filters()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("deploy-builds.json");

        await new BuildClient(ado.Http).ListDefinitionRunsAsync(
            "Sample Project", [52, 51, 52], "Dev Integration", 15, BuildStatus.Completed, BuildResult.Succeeded);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            Base + "build/builds?definitions=51%2C52&tagFilters=Dev%20Integration&statusFilter=completed&resultFilter=succeeded"
            + "&queryOrder=queueTimeDescending&$top=15&api-version=7.1");
    }

    [Test]
    public async Task ListDefinitionRuns_without_a_tag_or_filters_leaves_them_out()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("deploy-builds.json");

        await new BuildClient(ado.Http).ListDefinitionRunsAsync("Sample Project", [77], null, 40);

        await Assert.That(ado.SingleRequest.Uri.Query).IsEqualTo("?definitions=77&queryOrder=queueTimeDescending&$top=40&api-version=7.1");
    }

    [Test]
    public async Task ListDefinitionRuns_stops_at_top_without_following_the_continuation_token()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("deploy-builds.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "next-page"));

        var runs = await new BuildClient(ado.Http).ListDefinitionRunsAsync("Sample Project", [51], "Test", 1);

        await Assert.That(runs.Count).IsEqualTo(1);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments("Test,Prod")]
    [Arguments(" ")]
    public async Task DefinitionQuery_refuses_a_tag_that_would_split_or_is_empty(string tag)
    {
        await Assert.That(() => BuildClient.DefinitionQuery([51], tag, 10, null, null)).Throws<ArgumentException>();
    }

    [Test]
    public async Task DefinitionQuery_refuses_no_pipeline()
    {
        await Assert.That(() => BuildClient.DefinitionQuery([], null, 10, null, null)).Throws<ArgumentException>();
        await Assert.That(() => BuildClient.DefinitionQuery([0], null, 10, null, null)).Throws<ArgumentException>();
    }

    [Test]
    public async Task ListDefinitionRuns_maps_tags_the_last_change_and_the_template_parameters()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("deploy-builds.json");

        var runs = await new BuildClient(ado.Http).ListDefinitionRunsAsync("Sample Project", [51, 52], null, 10);

        var deploy = runs[0];
        await Assert.That(deploy.Tags!).IsEquivalentTo(["Test", "Prod"]);
        await Assert.That(deploy.LastChangedDate).IsEqualTo(new DateTimeOffset(2026, 12, 14, 9, 12, 30, 500, TimeSpan.Zero));
        await Assert.That(deploy.SourceBranch).IsEqualTo("refs/tags/v2.8.0");
        await Assert.That(deploy.SourceVersion).IsEqualTo(Commit);
        await Assert.That(deploy.GetTemplateParameter("environment")).IsEqualTo("Release");
        await Assert.That(deploy.GetTemplateParameter("deployApi")).IsEqualTo("true");
        await Assert.That(deploy.GetTemplateParameter("retries")).IsEqualTo("2");
        await Assert.That(deploy.GetTemplateParameter("notes")).IsNull();
        await Assert.That(deploy.GetTemplateParameter("includeDocs")).IsNull();
        await Assert.That(deploy.Parameters).IsEqualTo("""{"system.debug":"false"}""");

        var redeploy = runs[1];
        await Assert.That(redeploy.Tags).IsNull();
        await Assert.That(redeploy.TemplateParameters).IsNull();
        await Assert.That(redeploy.GetTemplateParameter("environment")).IsNull();
        await Assert.That(redeploy.Result).IsEqualTo(BuildResult.Succeeded);
    }

    // Tags and refs

    [Test]
    public async Task ListTags_asks_for_peeled_tags_by_prefix_and_escapes_the_repository()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("tag-refs.json");

        await new GitClient(ado.Http).ListTagsAsync("Sample Project", "orders api", "v");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            Base + "git/repositories/orders%20api/refs?filter=tags%2Fv&peelTags=true&$top=1000&api-version=7.1");
    }

    [Test]
    public async Task ListTags_maps_the_commit_of_annotated_and_lightweight_tags()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("tag-refs.json");

        var tags = await new GitClient(ado.Http).ListTagsAsync("Sample Project", "orders-api");

        await Assert.That(ado.SingleRequest.Uri.Query).StartsWith("?filter=tags%2F&peelTags=true");
        await Assert.That(tags.Select(t => t.Name!)).IsEquivalentTo(["refs/tags/v2.7.0", "refs/tags/v2.7.1", "refs/tags/v2.8.0"]);
        await Assert.That(tags[1].PeeledObjectId).IsNull();
        await Assert.That(tags[1].CommitId).IsEqualTo("2222222222222222222222222222222222222222");
        await Assert.That(tags[2].ObjectId).IsEqualTo("aaaa0000aaaa0000aaaa0000aaaa0000aaaa0000");
        await Assert.That(tags[2].CommitId).IsEqualTo(Commit);
    }

    [Test]
    public async Task ListTags_follows_the_continuation_token_until_max()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondFixture("tag-refs.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "page 2"))
            .RespondFixture("tag-refs.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "page 3"));

        var tags = await new GitClient(ado.Http).ListTagsAsync("Sample Project", "orders-api", max: 5);

        await Assert.That(tags.Count).IsEqualTo(5);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
        await Assert.That(ado.Handler.Requests[0].Uri.Query).Contains("$top=5");
        await Assert.That(ado.Handler.Requests[1].Uri.Query).Contains("continuationToken=page%202");
    }

    [Test]
    public async Task ListBranches_asks_for_one_page_by_prefix_and_escapes_it()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson($$"""{"value":[{"name":"refs/heads/feature/a&b","objectId":"{{Commit}}"}],"count":1}""");

        var branches = await new GitClient(ado.Http).ListBranchesAsync("Sample Project", "orders api", "feature/a&b?c=d#e");

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            Base + "git/repositories/orders%20api/refs?filter=heads%2Ffeature%2Fa%26b%3Fc%3Dd%23e&$top=1000&api-version=7.1");
        await Assert.That(branches.Single().Name).IsEqualTo("refs/heads/feature/a&b");
        await Assert.That(branches.Single().CommitId).IsEqualTo(Commit);
    }

    [Test]
    public async Task GetBranch_takes_only_the_exact_name_of_those_that_start_so()
    {
        var ado = new TestAdo();
        const string Answer = """{"value":[{"name":"refs/heads/main-old","objectId":"1111111111111111111111111111111111111111"},{"name":"refs/heads/Main","objectId":"2222222222222222222222222222222222222222"},{"name":"refs/heads/main","objectId":"3333333333333333333333333333333333333333"}],"count":3}""";
        ado.Handler.RespondJson(Answer).RespondJson(Answer);
        var git = new GitClient(ado.Http);

        await Assert.That((await git.GetBranchAsync("Sample Project", "orders-api", "main"))!.CommitId).IsEqualTo("3333333333333333333333333333333333333333");
        await Assert.That(await git.GetBranchAsync("Sample Project", "orders-api", "mai")).IsNull();
    }

    [Test]
    public async Task GetBranch_does_not_guess_when_a_full_page_lacks_the_name()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("{\"value\":["
            + string.Join(",", Enumerable.Range(0, GitClient.RefsPageSize).Select(i => $"{{\"name\":\"refs/heads/a{i}\",\"objectId\":\"{Commit}\"}}")) + "]}");

        var thrown = await Assert.That(async () => await new GitClient(ado.Http).GetBranchAsync("Sample Project", "orders-api", "a")).Throws<AdoApiException>();

        await Assert.That(thrown!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
    }

    [Test]
    public async Task GetAnnotatedTag_reads_the_tagged_commit_and_the_tag_date()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("annotated-tag.json");

        var tag = await new GitClient(ado.Http).GetAnnotatedTagAsync("Sample Project", "orders-api", "AAAA0000AAAA0000AAAA0000AAAA0000AAAA0000");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            Base + "git/repositories/orders-api/annotatedtags/aaaa0000aaaa0000aaaa0000aaaa0000aaaa0000?api-version=7.1");
        await Assert.That(tag.Name).IsEqualTo("v2.8.0");
        await Assert.That(tag.TaggedObject!.ObjectId).IsEqualTo(Commit);
        await Assert.That(tag.TaggedObject.ObjectType).IsEqualTo(GitObjectType.Commit);
        await Assert.That(tag.TaggedBy!.Date).IsEqualTo(new DateTimeOffset(2026, 12, 14, 8, 5, 0, TimeSpan.Zero));
    }

    [Test]
    public async Task GetAnnotatedTag_refuses_an_id_that_is_not_a_sha_before_sending()
    {
        var ado = new TestAdo();

        await Assert.That(() => new GitClient(ado.Http).GetAnnotatedTagAsync("Sample Project", "orders-api", "../refs")).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    // Commits

    [Test]
    public async Task GetCommits_posts_the_ids_lower_case_without_repeats()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("commits-batch.json");

        var commits = await new GitClient(ado.Http).GetCommitsAsync(
            "Sample Project", "orders-api", [Commit.ToUpperInvariant(), Commit, "3333333333333333333333333333333333333333"]);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Base + "git/repositories/orders-api/commitsbatch?$top=2&api-version=7.1");
        await Assert.That(request.Body).IsEqualTo($$"""{"ids":["{{Commit}}","3333333333333333333333333333333333333333"]}""");
        await Assert.That(commits[0].Committer!.Date).IsEqualTo(new DateTimeOffset(2026, 12, 13, 16, 41, 0, TimeSpan.Zero));
    }

    [Test]
    public async Task GetCommits_sends_one_call_per_hundred_ids_and_nothing_for_none()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("commits-batch.json").RespondFixture("commits-batch.json");
        var ids = Enumerable.Range(0, 150).Select(i => i.ToString("x40", System.Globalization.CultureInfo.InvariantCulture)).ToList();

        await new GitClient(ado.Http).GetCommitsAsync("Sample Project", "orders-api", ids);
        var none = await new GitClient(new TestAdo().Http).GetCommitsAsync("Sample Project", "orders-api", []);

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
        await Assert.That(ado.Handler.Requests[1].Uri.Query).StartsWith("?$top=50&");
        await Assert.That(none).IsEmpty();
    }

    [Test]
    public async Task GetCommitRange_sends_older_as_item_version_and_newer_as_compare_version_and_asks_one_more()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("commits-batch.json");

        var range = await new GitClient(ado.Http).GetCommitRangeAsync(
            "Sample Project", "orders-api", GitVersionDescriptor.Tag("refs/tags/v2.7.0"), GitVersionDescriptor.Branch("refs/heads/main"), max: 2);

        var request = ado.SingleRequest;
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Base + "git/repositories/orders-api/commitsbatch?$top=3&api-version=7.1");
        await Assert.That(request.Body).IsEqualTo(
            """{"itemVersion":{"version":"v2.7.0","versionType":"tag"},"compareVersion":{"version":"main","versionType":"branch"}}""");
        await Assert.That(range.Commits.Count).IsEqualTo(2);
        await Assert.That(range.MayHaveMore).IsTrue();
    }

    [Test]
    public async Task GetCommitRange_under_the_cap_has_no_more()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("commits-batch.json");

        var range = await new GitClient(ado.Http).GetCommitRangeAsync(
            "Sample Project", "orders-api", GitVersionDescriptor.Commit(OlderCommit.ToUpperInvariant()), GitVersionDescriptor.Tag("v2.8.0"));

        await Assert.That(ado.SingleRequest.Uri.Query).StartsWith("?$top=1001&");
        await Assert.That(ado.SingleRequest.Body).Contains($$"""{"version":"{{OlderCommit}}","versionType":"commit"}""");
        await Assert.That(range.Commits.Count).IsEqualTo(3);
        await Assert.That(range.MayHaveMore).IsFalse();
    }

    // Ancestry

    [Test]
    public async Task GetCommonCommit_asks_for_one_change_and_reads_only_the_merge_base()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("diffs-commits.json");

        var common = await new GitClient(ado.Http).GetCommonCommitAsync("Sample Project", "orders-api", OlderCommit, Commit.ToUpperInvariant());

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            Base + $"git/repositories/orders-api/diffs/commits?baseVersion={OlderCommit}&baseVersionType=commit"
            + $"&targetVersion={Commit}&targetVersionType=commit&$top=1&api-version=7.1");
        await Assert.That(common).IsEqualTo(OlderCommit);
    }

    [Test]
    public async Task GetCommonCommit_without_a_merge_base_is_null()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"baseCommit":"0f1e2d3c4b5a69788796a5b4c3d2e1f0a9b8c7d6","changes":[]}""");

        var common = await new GitClient(ado.Http).GetCommonCommitAsync("Sample Project", "orders-api", OlderCommit, Commit);

        await Assert.That(common).IsNull();
    }

    [Test]
    public async Task GetCommonCommit_refuses_a_branch_name_before_sending()
    {
        var ado = new TestAdo();

        await Assert.That(() => new GitClient(ado.Http).GetCommonCommitAsync("Sample Project", "orders-api", "main", Commit)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    // Work items of commits and pull requests

    [Test]
    public async Task ArtifactUris_builds_commit_and_pull_request_uris()
    {
        await Assert.That(ArtifactUris.Commit(_project, _repository, Commit.ToUpperInvariant())).IsEqualTo(
            "vstfs:///Git/Commit/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2F" + Commit);
        await Assert.That(ArtifactUris.PullRequest(_project, _repository, 4821)).IsEqualTo(
            "vstfs:///Git/PullRequestId/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2F4821");
        await Assert.That(() => ArtifactUris.Commit(_project, _repository, "main")).Throws<ArgumentException>();
        await Assert.That(() => ArtifactUris.PullRequest(_project, _repository, 0)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task ArtifactUris_reads_back_what_it_builds_and_plain_slashes()
    {
        await Assert.That(ArtifactUris.TryParse(ArtifactUris.PullRequest(_project, _repository, 4821), out var pr)).IsTrue();
        await Assert.That(pr).IsEqualTo(new GitArtifact(GitArtifactKind.PullRequest, _project, _repository, null, 4821));

        await Assert.That(ArtifactUris.TryParse(
            $"VSTFS:///Git/Commit/{_project}%2f{_repository}%2f{Commit.ToUpperInvariant()}", out var commit)).IsTrue();
        await Assert.That(commit).IsEqualTo(new GitArtifact(GitArtifactKind.Commit, _project, _repository, Commit, null));

        await Assert.That(ArtifactUris.TryParse($"vstfs:///Git/PullRequestId/{_project}/{_repository}/17", out var slashes)).IsTrue();
        await Assert.That(slashes!.PullRequestId).IsEqualTo(17);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("https://dev.azure.com/contoso-test/_apis/wit/workItems/4150")]
    [Arguments("vstfs:///Git/Ref/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2FGBmain")]
    [Arguments("vstfs:///Build/Build/9122")]
    [Arguments("vstfs:///Git/PullRequestId/Sample%20Project%2Forders-api%2F4821")]
    [Arguments("vstfs:///Git/PullRequestId/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2F0")]
    [Arguments("vstfs:///Git/PullRequestId/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2F-3")]
    [Arguments("vstfs:///Git/PullRequestId/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2F99999999999")]
    [Arguments("vstfs:///Git/PullRequestId/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2F48 21")]
    [Arguments("vstfs:///Git/Commit/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2Fa1b2c3")]
    [Arguments("vstfs:///Git/Commit/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000201%2Fa1b2c3d4e5f60718293a4b5c6d7e8f9012345678%2Fx")]
    [Arguments("vstfs:///Git/Commit/5a3c1e00-0000-4000-8000-000000000201%2Fa1b2c3d4e5f60718293a4b5c6d7e8f9012345678")]
    public async Task ArtifactUris_refuses_anything_else(string? uri)
    {
        await Assert.That(ArtifactUris.TryParse(uri, out var artifact)).IsFalse();
        await Assert.That(artifact).IsNull();
    }

    [Test]
    public async Task QueryArtifactUris_posts_the_uris_and_maps_each_to_its_work_item_ids()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("artifact-uri-query.json");
        var linked = ArtifactUris.Commit(_project, _repository, Commit);
        var unlinked = ArtifactUris.Commit(_project, _repository, "3333333333333333333333333333333333333333");
        var missing = ArtifactUris.Commit(_project, _repository, "4444444444444444444444444444444444444444");

        var found = await new WorkItemsClient(ado.Http).QueryArtifactUrisAsync("Sample Project", [linked, unlinked, missing, linked]);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Base + "wit/artifacturiquery?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo($$"""{"artifactUris":["{{linked}}","{{unlinked}}","{{missing}}"]}""");
        await Assert.That(found[linked]).IsEquivalentTo([4101, 4102]);
        await Assert.That(found[linked.ToUpperInvariant()]).IsEquivalentTo([4101, 4102]);
        await Assert.That(found[unlinked]).IsEmpty();
        await Assert.That(found[missing]).IsEmpty();
    }

    [Test]
    public async Task QueryArtifactUris_with_none_sends_nothing()
    {
        var ado = new TestAdo();

        var found = await new WorkItemsClient(ado.Http).QueryArtifactUrisAsync("Sample Project", []);

        await Assert.That(found).IsEmpty();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task GetDetails_maps_artifact_links_to_pull_requests_and_commits()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("workitems-relations.json");

        var item = (await new WorkItemsClient(ado.Http).GetDetailsAsync(4101))!;

        var relations = item.Relations!;
        await Assert.That(relations.Count).IsEqualTo(3);
        await Assert.That(relations[0].IsArtifactLink).IsTrue();
        await Assert.That(relations[0].Name).IsEqualTo(WorkItemRelation.PullRequestName);
        await Assert.That(ArtifactUris.TryParse(relations[0].Url, out var pr)).IsTrue();
        await Assert.That(pr!.PullRequestId).IsEqualTo(4821);
        await Assert.That(relations[1].Name).IsEqualTo(WorkItemRelation.FixedInCommitName);
        await Assert.That(ArtifactUris.TryParse(relations[1].Url, out var commit)).IsTrue();
        await Assert.That(commit!.CommitId).IsEqualTo(Commit);
        await Assert.That(relations[2].IsArtifactLink).IsFalse();
        await Assert.That(relations[2].Name).IsEqualTo("Child");
        await Assert.That(ArtifactUris.TryParse(relations[2].Url, out _)).IsFalse();
    }

    // Queue a run, and its dry run

    [Test]
    public async Task RunBody_names_the_ref_and_the_parameters_in_order()
    {
        var body = PipelinesClient.RunBody("refs/tags/v2.8.0", [new("environment", "Release"), new("deployApi", "true"), new("deployWeb", "false")]);

        await Assert.That(JsonSerializer.Serialize(body, AdoJsonContext.Default.RunPipelineParameters)).IsEqualTo(
            """{"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":{"environment":"Release","deployApi":"true","deployWeb":"false"}}""");
        await Assert.That(JsonSerializer.Serialize(PipelinesClient.PreviewBody(body), AdoJsonContext.Default.RunPipelineParameters)).IsEqualTo(
            """{"previewRun":true,"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":{"environment":"Release","deployApi":"true","deployWeb":"false"}}""");
    }

    [Test]
    public async Task RunBody_names_the_commit_beside_the_ref_and_its_dry_run_keeps_it()
    {
        var body = PipelinesClient.RunBody("refs/heads/main", version: Commit.ToUpperInvariant());

        await Assert.That(JsonSerializer.Serialize(body, AdoJsonContext.Default.RunPipelineParameters)).IsEqualTo(
            $$$$$"""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"{{{{{Commit}}}}}"}}}}""");
        await Assert.That(JsonSerializer.Serialize(PipelinesClient.PreviewBody(body), AdoJsonContext.Default.RunPipelineParameters)).IsEqualTo(
            $$$$$"""{"previewRun":true,"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"{{{{{Commit}}}}}"}}}}""");
        foreach (var bad in new[] { "main", "3f9c2ab", string.Empty, new string('g', 40) })
        {
            await Assert.That(() => PipelinesClient.RunBody("refs/heads/main", version: bad)).Throws<ArgumentException>();
        }
    }

    [Test]
    public async Task A_runs_answer_says_the_commit_it_builds_when_it_is_sent()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondJson($$$$$"""{"id":7,"name":"1","state":"inProgress","resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"{{{{{Commit}}}}}"}}}}""")
            .RespondJson("""{"id":8,"name":"2","state":"inProgress"}""");
        var client = new PipelinesClient(ado.Http);

        await Assert.That((await client.RunAsync("Sample Project", 51, PipelinesClient.RunBody("refs/heads/main"))).SelfVersion).IsEqualTo(Commit);
        await Assert.That((await client.RunAsync("Sample Project", 51, PipelinesClient.RunBody("refs/heads/main"))).SelfVersion).IsNull();
    }

    [Test]
    public async Task RunBody_without_parameters_sends_only_the_ref_and_refuses_a_short_ref_or_a_repeated_name()
    {
        await Assert.That(JsonSerializer.Serialize(PipelinesClient.RunBody("refs/heads/main"), AdoJsonContext.Default.RunPipelineParameters))
            .IsEqualTo("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main"}}}}""");
        await Assert.That(() => PipelinesClient.RunBody("v2.8.0")).Throws<ArgumentException>();
        await Assert.That(() => PipelinesClient.RunBody("refs/heads/main", [new("a", "1"), new("a", "2")])).Throws<ArgumentException>();
    }

    [Test]
    public async Task RunBody_sends_variables_by_name_and_its_dry_run_keeps_them()
    {
        var body = PipelinesClient.RunBody("refs/heads/main", null, [new("runIntegrationTests", "true"), new("buildConfiguration", "Debug")]);

        await Assert.That(JsonSerializer.Serialize(body, AdoJsonContext.Default.RunPipelineParameters)).IsEqualTo(
            """{"resources":{"repositories":{"self":{"refName":"refs/heads/main"}}},"variables":{"runIntegrationTests":{"value":"true"},"buildConfiguration":{"value":"Debug"}}}""");
        await Assert.That(JsonSerializer.Serialize(PipelinesClient.PreviewBody(body), AdoJsonContext.Default.RunPipelineParameters)).IsEqualTo(
            """{"previewRun":true,"resources":{"repositories":{"self":{"refName":"refs/heads/main"}}},"variables":{"runIntegrationTests":{"value":"true"},"buildConfiguration":{"value":"Debug"}}}""");

        // None given: no variables key at all; a name given twice or blank is refused.
        await Assert.That(JsonSerializer.Serialize(PipelinesClient.RunBody("refs/heads/main", null, []), AdoJsonContext.Default.RunPipelineParameters))
            .IsEqualTo("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main"}}}}""");
        await Assert.That(() => PipelinesClient.RunBody("refs/heads/main", null, [new("a", "1"), new("a", "2")])).Throws<ArgumentException>();
        await Assert.That(() => PipelinesClient.RunBody("refs/heads/main", null, [new(" ", "1")])).Throws<ArgumentException>();
    }

    [Test]
    public async Task PlainRunBody_sends_nothing_and_its_dry_run_only_the_preview_flag()
    {
        var body = PipelinesClient.PlainRunBody();

        await Assert.That(JsonSerializer.Serialize(body, AdoJsonContext.Default.RunPipelineParameters)).IsEqualTo("{}");
        await Assert.That(JsonSerializer.Serialize(PipelinesClient.PreviewBody(body), AdoJsonContext.Default.RunPipelineParameters))
            .IsEqualTo("""{"previewRun":true}""");

        var ado = new TestAdo();
        ado.Handler.RespondFixture("pipeline-run.json");
        await new PipelinesClient(ado.Http).RunAsync("Sample Project", 54, body);
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(Base + "pipelines/54/runs?api-version=7.1");
        await Assert.That(ado.SingleRequest.Body).IsEqualTo("{}");
    }

    [Test]
    public async Task Run_posts_the_body_to_the_pipeline_and_reads_the_run()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pipeline-run.json");
        var body = PipelinesClient.RunBody("refs/tags/v2.8.0", [new("environment", "Release")]);

        var run = await new PipelinesClient(ado.Http).RunAsync("Sample Project", 51, body);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Base + "pipelines/51/runs?api-version=7.1");
        await Assert.That(request.ContentType).IsEqualTo("application/json");
        await Assert.That(request.Body).IsEqualTo(JsonSerializer.Serialize(body, AdoJsonContext.Default.RunPipelineParameters));
        await Assert.That(run.Id).IsEqualTo(9134);
        await Assert.That(run.Name).IsEqualTo("20261214.5");
        await Assert.That(run.State).IsEqualTo(PipelineRunState.InProgress);
        await Assert.That(run.FinalYaml).IsNull();
    }

    [Test]
    public async Task PreviewRun_sends_the_same_body_marked_preview_and_reads_the_final_yaml()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("pipeline-preview.json");
        var body = PipelinesClient.RunBody("refs/tags/v2.8.0", [new("environment", "Release")]);

        var preview = await new PipelinesClient(ado.Http).PreviewRunAsync("Sample Project", 51, body);

        await Assert.That(ado.SingleRequest.Body).IsEqualTo(
            """{"previewRun":true,"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":{"environment":"Release"}}""");
        await Assert.That(preview.FinalYaml).StartsWith("parameters:\n- name: environment");
        await Assert.That(preview.State).IsEqualTo(PipelineRunState.Unknown);
    }

    [Test]
    public async Task PreviewRun_refusal_is_a_safe_showable_message_with_no_body_or_query_in_the_path()
    {
        var ado = new TestAdo();
        var echoed = Fixture.Read("error-preview-run.json").Replace("is not a valid value.", "is not a valid value. Token " + TestAdo.Pat, StringComparison.Ordinal);
        ado.Handler.Respond(HttpStatusCode.BadRequest, echoed);
        var body = PipelinesClient.RunBody("refs/tags/v2.8.0", [new("environment", "Staging")]);

        var ex = await Assert.ThrowsAsync<AdoApiException>(() => new PipelinesClient(ado.Http).PreviewRunAsync("Sample Project", 51, body));

        await Assert.That(ex!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(ex.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(ex.TypeKey).IsEqualTo("PipelineValidationException");
        await Assert.That(ex.Message).Contains("HTTP 400");
        await Assert.That(ex.Message).Contains("The 'environment' parameter value 'Staging' is not a valid value.");
        await Assert.That(ex.Message).DoesNotContain(TestAdo.Pat);
        await Assert.That(ex.Message).DoesNotContain("internal stack");
        await Assert.That(ex.Message).DoesNotContain("Raw inner detail");
        await Assert.That(ex.Message).DoesNotContain("Microsoft.Azure.Pipelines.WebApi");
        await Assert.That(ex.Message).DoesNotContain("{");
        await Assert.That(ex.RequestPath).IsEqualTo("POST Sample%20Project/_apis/pipelines/51/runs");
    }

    [Test]
    public async Task Run_refused_for_a_missing_scope_is_forbidden()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Forbidden, """{"message":"Access denied. Alex Example needs Queue builds permissions.","typeKey":"AccessDeniedException"}""");

        var ex = await Assert.ThrowsAsync<AdoApiException>(() =>
            new PipelinesClient(ado.Http).RunAsync("Sample Project", 51, PipelinesClient.RunBody("refs/heads/main")));

        await Assert.That(ex!.Kind).IsEqualTo(AdoErrorKind.Forbidden);
        await Assert.That(ex.RequestPath).IsEqualTo("POST Sample%20Project/_apis/pipelines/51/runs");
    }

    // Rerun a stage with all its jobs

    [Test]
    public async Task RetryStage_with_all_jobs_sends_force_and_no_dependencies()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK);

        await new BuildClient(ado.Http).RetryStageAsync("Sample Project", 9122, "deploy_prod", allJobs: true);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Base + "build/builds/9122/stages/deploy_prod?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo("""{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false}""");
    }

    [Test]
    public async Task The_failed_jobs_body_is_unchanged()
    {
        await Assert.That(JsonSerializer.Serialize(BuildClient.RetryStageBody, AdoJsonContext.Default.UpdateStageParameters))
            .IsEqualTo("""{"state":"retry","forceRetryAllJobs":false}""");
        await Assert.That(BuildClient.RetryStage(allJobs: false)).IsEqualTo(BuildClient.RetryStageBody);
    }
}
