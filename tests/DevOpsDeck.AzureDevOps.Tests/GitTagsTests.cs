using System.Net;
using System.Reflection;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// Creating a tag (Refs - Update Refs, Annotated Tags - Create) and the commits to choose from: the bodies, that a tag that
/// exists can never be moved or deleted by them, that they are sent once, and what an answer without the tag means.
/// </summary>
public class GitTagsTests
{
    private const string Base = "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/orders%20api/";
    private const string Commit = "1111111111111111111111111111111111111111";
    private const string Zeros = "0000000000000000000000000000000000000000";

    private const string Created = $$"""
        { "value": [ { "repositoryId": "0a1b2c3d-0000-4000-8000-000000000501", "name": "refs/tags/v2.9.0", "oldObjectId": "{{Zeros}}",
          "newObjectId": "{{Commit}}", "isLocked": false, "updateStatus": "succeeded", "success": true } ], "count": 1 }
        """;

    [Test]
    public async Task A_tag_without_a_message_is_one_new_ref()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(Created);

        var result = await new GitClient(ado.Http).CreateTagAsync("Sample Project", "orders api", "v2.9.0", Commit.ToUpperInvariant());

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Base + "refs?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo($$"""[{"name":"refs/tags/v2.9.0","oldObjectId":"{{Zeros}}","newObjectId":"{{Commit}}"}]""");
        await Assert.That(result.Success).IsTrue();
        await Assert.That(result.UpdateStatus).IsEqualTo(GitRefUpdateStatus.Succeeded);
    }

    /// <summary>The old id is what makes a request a creation: with 40 zeros Azure DevOps refuses a name that exists.</summary>
    [Test]
    [Arguments("v2.9.0")]
    [Arguments("nightly")]
    [Arguments("a/b/c")]
    public async Task The_old_id_is_always_forty_zeros_and_the_new_one_never(string name)
    {
        var update = GitClient.TagBody(name, Commit).Single();

        await Assert.That(update.OldObjectId).IsEqualTo(Zeros);
        await Assert.That(update.Name).IsEqualTo("refs/tags/" + name);
        await Assert.That(() => GitClient.TagBody(name, Zeros)).Throws<ArgumentException>();
        await Assert.That(() => GitClient.TagBody(name, "")).Throws<ArgumentException>();
        await Assert.That(() => GitClient.TagBody("refs/heads/" + name, Commit)).Throws<ArgumentException>();
    }

    /// <summary>No other method of the client takes or gives a ref update, so none could move or delete a tag.</summary>
    [Test]
    public async Task Only_creating_a_tag_sends_a_ref_update()
    {
        var methods = typeof(GitClient).Assembly.GetExportedTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => m.DeclaringType != typeof(GitRefUpdate) && m.DeclaringType != typeof(GitRefUpdateResult)
                && m.DeclaringType?.Namespace != "DevOpsDeck.AzureDevOps.Json"
                && (m.ToString() ?? string.Empty).Contains("GitRefUpdate", StringComparison.Ordinal)
                && !(m.ToString() ?? string.Empty).Contains("GitRefUpdateStatus", StringComparison.Ordinal))
            .Select(m => m.Name)
            .Order(StringComparer.Ordinal);

        await Assert.That(string.Join(", ", methods)).IsEqualTo("CreateTagAsync, TagBody");
    }

    [Test]
    public async Task A_refusal_comes_with_http_200_and_is_told_by_the_answer()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "value": [ { "name": "refs/tags/v2.9.0", "updateStatus": "createTagPermissionRequired", "success": false } ], "count": 1 }""");

        var result = await new GitClient(ado.Http).CreateTagAsync("P", "r", "v2.9.0", Commit);

        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.UpdateStatus).IsEqualTo(GitRefUpdateStatus.CreateTagPermissionRequired);
    }

    /// <summary>It was accepted, and nothing says what became of it: the caller has to look, not to send again.</summary>
    [Test]
    [Arguments("""{ "value": [], "count": 0 }""")]
    [Arguments("""{ "count": 0 }""")]
    [Arguments("""{ "value": [ { "name": "refs/tags/v2.9.0" } ], "count": 1 }""")]
    public async Task An_answer_that_does_not_say_may_have_arrived(string json)
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(json);

        var thrown = await Assert.That(async () => await new GitClient(ado.Http).CreateTagAsync("P", "r", "v2.9.0", Commit)).Throws<AdoApiException>();

        await Assert.That(thrown!.WriteMayHaveArrived).IsTrue();
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_tag_with_a_message_is_an_annotated_one()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson($$"""{ "name": "refs/tags/v2.9.0", "objectId": "2222222222222222222222222222222222222222", "taggedObject": { "objectId": "{{Commit}}", "objectType": "commit" } }""");

        var tag = await new GitClient(ado.Http).CreateAnnotatedTagAsync("Sample Project", "orders api", "v2.9.0", Commit, "Version 2.9.0");

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Base + "annotatedtags?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo($$"""{"name":"v2.9.0","taggedObject":{"objectId":"{{Commit}}"},"message":"Version 2.9.0"}""");
        await Assert.That(tag.TaggedObject!.ObjectId).IsEqualTo(Commit);
        await Assert.That(() => GitClient.AnnotatedTagBody("v2.9.0", Commit, " ")).Throws<ArgumentException>();
    }

    /// <summary>A 503 may have been carried out, and a tag may start pipelines.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_tag_is_never_sent_twice(bool withMessage)
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.ServiceUnavailable, "{}", configure: r => r.Headers.Add("Retry-After", "1"));
        var git = new GitClient(ado.Http);

        var thrown = await Assert.That(async () =>
        {
            if (withMessage)
            {
                await git.CreateAnnotatedTagAsync("P", "r", "v2.9.0", Commit, "m");
            }
            else
            {
                await git.CreateTagAsync("P", "r", "v2.9.0", Commit);
            }
        }).Throws<AdoApiException>();

        await Assert.That(thrown!.WriteMayHaveArrived).IsTrue();
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_page_of_commits_is_read_from_a_commit()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson($$"""{ "value": [ { "commitId": "{{Commit}}", "comment": "Round the VAT once" } ], "count": 1 }""");

        var commits = await new GitClient(ado.Http).ListCommitsAsync("Sample Project", "orders api", Commit, 50, 25);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(Base
            + $"commits?searchCriteria.itemVersion.version={Commit}&searchCriteria.itemVersion.versionType=commit&searchCriteria.$skip=50&searchCriteria.$top=25&api-version=7.1");
        await Assert.That(commits.Single().Comment).IsEqualTo("Round the VAT once");
        await Assert.That(async () => await new GitClient(ado.Http).ListCommitsAsync("P", "r", "main", 0, 25)).Throws<ArgumentException>();
    }

    [Test]
    public async Task A_commit_is_found_by_the_start_of_its_id_and_another_answer_is_none()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondJson($$"""{ "commitId": "{{Commit}}", "comment": "Round the VAT once" }""")
            .RespondJson("""{ "commitId": "2222222222222222222222222222222222222222" }""")
            .Respond(HttpStatusCode.NotFound, """{ "message": "TF401175" }""");
        var git = new GitClient(ado.Http);

        await Assert.That((await git.FindCommitAsync("P", "r", "1111111"))?.CommitId).IsEqualTo(Commit);
        await Assert.That(ado.Handler.Requests[0].Uri.AbsolutePath).EndsWith("/commits/1111111");
        await Assert.That(await git.FindCommitAsync("P", "r", "1111111")).IsNull();
        await Assert.That(await git.FindCommitAsync("P", "r", "1111111")).IsNull();
        await Assert.That(async () => await git.FindCommitAsync("P", "r", "111111")).Throws<ArgumentException>();
        await Assert.That(async () => await git.FindCommitAsync("P", "r", "../refs1")).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(3);
    }

    [Test]
    public async Task A_repositorys_runs_are_asked_for_by_its_id_and_the_full_ref()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "value": [], "count": 0 }""");
        var id = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000501");

        await new BuildClient(ado.Http).ListRepositoryRunsAsync("Sample Project", id, "refs/tags/v2.8.0", 100);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds?repositoryId={id:D}&repositoryType=TfsGit&branchName=refs%2Ftags%2Fv2.8.0&queryOrder=queueTimeDescending&$top=100&api-version=7.1");
    }
}
