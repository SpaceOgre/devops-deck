using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// One commit with its changes (Commits - Get with <c>changeCount</c>), read when a commit is opened on the pull request
/// pane's Commits tab: its address on the organisation's own host, its parents, and its changes as the documented sample
/// gives them (no object ids, a folder among them, a rename's old path).
/// </summary>
public class GitCommitTests
{
    private static readonly Guid _repositoryId = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000501");
    private const string Commit = "86F7E437FAA5A7FCE15D1DDCB9EAEAEA377667B8";

    private const string MergeCommit = """
        {
          "commitId": "e9d71f5ee7c92d6dc9e92ffdad17b8bd49418f98",
          "parents": [ "84a516841ba77a5b4648de2cd0dfcb30ea46dbb4", "d000000000000000000000000000000000004821" ],
          "author": { "name": "Alex Example", "email": "alex@example.invalid", "date": "2026-12-13T16:25:00Z" },
          "committer": { "name": "Alex Example", "email": "alex@example.invalid", "date": "2026-12-13T16:25:00Z" },
          "comment": "Merge branch 'main' into feature/export-retry",
          "changeCounts": { "Edit": 1, "Rename": 1, "Add": 1 },
          "changes": [
            { "item": { "gitObjectType": "tree", "path": "/deploy", "isFolder": true }, "changeType": "edit" },
            { "item": { "gitObjectType": "blob", "path": "/deploy/export-worker.yaml" }, "changeType": "edit" },
            { "item": { "gitObjectType": "blob", "path": "/web/src/export/budget.ts" }, "changeType": "edit, rename",
              "originalPath": "/web/src/export/retryBudget.ts" },
            { "item": { "gitObjectType": "blob", "path": "/web/src/export/new.ts" }, "changeType": "add" }
          ],
          "commitTooManyChanges": true
        }
        """;

    [Test]
    public async Task A_commit_is_read_with_its_changes_on_the_organisations_host()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(MergeCommit);

        await new GitClient(ado.Http).GetCommitAsync("Sample Project", _repositoryId, Commit, 1000);

        var request = ado.SingleRequest;
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/commits/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8?changeCount=1000&api-version=7.1");
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(request.AuthScheme).IsEqualTo("Basic");
        await Assert.That(GitClient.CommitPath("Sample Project", _repositoryId, Commit)).EndsWith("/commits/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8");
    }

    [Test]
    public async Task Its_parents_and_changes_are_read_as_the_documented_sample_gives_them()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(MergeCommit);

        var commit = await new GitClient(ado.Http).GetCommitAsync("P", _repositoryId, Commit, 1000);

        await Assert.That(commit.Parents!.Count).IsEqualTo(2);
        await Assert.That(commit.Parents[0]).IsEqualTo("84a516841ba77a5b4648de2cd0dfcb30ea46dbb4");
        await Assert.That(commit.Parents[1]).IsEqualTo("d000000000000000000000000000000000004821");
        await Assert.That(commit.Comment).IsEqualTo("Merge branch 'main' into feature/export-retry");
        await Assert.That(commit.Author!.Name).IsEqualTo("Alex Example");
        await Assert.That(commit.CommitTooManyChanges).IsTrue();
        var changes = commit.Changes!;
        await Assert.That(changes.Count).IsEqualTo(4);
        await Assert.That(changes[0].Item!.IsFolder).IsTrue();
        await Assert.That(changes[1].ChangeType).IsEqualTo(VersionControlChangeType.Edit);
        await Assert.That(changes[1].Item!.ObjectId).IsNull();
        await Assert.That(changes[2].ChangeType).IsEqualTo(VersionControlChangeType.Edit | VersionControlChangeType.Rename);
        await Assert.That(changes[2].OriginalPath).IsEqualTo("/web/src/export/retryBudget.ts");
        await Assert.That(changes[3].ChangeType).IsEqualTo(VersionControlChangeType.Add);
    }

    [Test]
    [Arguments("abc")]
    [Arguments("86f7e437")]
    [Arguments("../../_apis/projects?x=00000000000000000000000")]
    public async Task Only_a_forty_hex_digit_commit_id_is_put_in_the_address(string id)
    {
        var ado = new TestAdo();

        await Assert.That(() => new GitClient(ado.Http).GetCommitAsync("P", _repositoryId, id, 1000)).Throws<ArgumentException>();
        await Assert.That(() => new GitClient(ado.Http).GetCommitAsync("P", _repositoryId, Commit, 0)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }
}
