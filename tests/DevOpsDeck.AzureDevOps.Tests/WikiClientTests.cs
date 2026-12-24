using System.Net;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>The Wiki area's reads (<see cref="WikiClient"/>) and the commit that says who changed a page last.</summary>
public class WikiClientTests
{
    private static readonly Guid _wiki = new("0f3c1d7a-4f0e-4f5e-9a53-6b2f7f0c1a01");

    [Test]
    public async Task List_reads_the_projects_own_wiki_and_a_published_one()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("wikis.json");

        var wikis = await new WikiClient(ado.Http).ListAsync("Sample Project");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wiki/wikis?api-version=7.1");
        await Assert.That(wikis.Count).IsEqualTo(2);
        await Assert.That(wikis[0].Type).IsEqualTo(WikiType.ProjectWiki);
        await Assert.That(wikis[0].IsDisabled).IsFalse();
        await Assert.That(wikis[1].Type).IsEqualTo(WikiType.CodeWiki);
        await Assert.That(wikis[1].MappedPath).IsEqualTo("/docs");
        await Assert.That(string.Join(' ', wikis[1].Versions!.Select(v => v.Version))).IsEqualTo("main release/2.8");
        await Assert.That(wikis[1].IsDisabled).IsTrue();
    }

    [Test]
    public async Task GetPage_asks_for_one_level_and_the_text_on_the_branch()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("wiki-page.json");

        var page = await new WikiClient(ado.Http).GetPageAsync("Sample Project", _wiki, "/How we work", "release/2.8", content: true, WikiPagesBelow.OneLevel);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wiki/wikis/0f3c1d7a-4f0e-4f5e-9a53-6b2f7f0c1a01/pages"
            + "?path=%2FHow%20we%20work&recursionLevel=oneLevel&includeContent=true"
            + "&versionDescriptor.version=release%2F2.8&versionDescriptor.versionType=branch&api-version=7.1");
        await Assert.That(page.Id).IsEqualTo(12);
        await Assert.That(page.Content).IsEqualTo("# How we work\n\nStart here.");
        await Assert.That(page.SubPages!.Count).IsEqualTo(3);
        await Assert.That(page.SubPages[0].Id).IsNull();
        await Assert.That(page.SubPages[0].IsParentPage).IsFalse();
        await Assert.That(page.SubPages[2].IsParentPage).IsTrue();
        await Assert.That(page.SubPages[2].Order).IsEqualTo(1);
    }

    [Test]
    public async Task GetPage_without_a_branch_names_none()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("wiki-page.json");

        await new WikiClient(ado.Http).GetPageAsync("Sample Project", _wiki, WikiClient.Root, null, content: false, WikiPagesBelow.None);

        await Assert.That(ado.SingleRequest.Uri.Query).IsEqualTo("?path=%2F&recursionLevel=none&includeContent=false&api-version=7.1");
    }

    [Test]
    public async Task GetPage_can_ask_for_every_page_below()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("wiki-page.json");

        await new WikiClient(ado.Http).GetPageAsync("Sample Project", _wiki, WikiClient.Root, "wikiMain", content: false, WikiPagesBelow.All);

        await Assert.That(ado.SingleRequest.Uri.Query).Contains("recursionLevel=full&includeContent=false");
    }

    [Test]
    public async Task GetPageById_asks_for_the_page_by_its_number()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("wiki-page.json");

        var page = await new WikiClient(ado.Http).GetPageByIdAsync("Sample Project", _wiki, 12);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wiki/wikis/0f3c1d7a-4f0e-4f5e-9a53-6b2f7f0c1a01/pages/12?includeContent=true&api-version=7.1");
        await Assert.That(page.Path).IsEqualTo("/How we work");
    }

    [Test]
    public async Task A_token_without_the_wiki_scope_is_a_refusal()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Forbidden, "{}");

        var failure = await Assert.That(async () => await new WikiClient(ado.Http).ListAsync("Sample Project")).Throws<AdoApiException>();

        await Assert.That(failure!.Kind).IsEqualTo(AdoErrorKind.Forbidden);
        await Assert.That(failure.RequestPath).IsEqualTo("GET Sample%20Project/_apis/wiki/wikis");
    }

    [Test]
    public async Task GetLastCommit_asks_for_the_newest_commit_of_one_file()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            { "count": 1, "value": [ { "commitId": "a1b2c3d4e5f60718293a4b5c6d7e8f9001122334", "author": { "name": "Noor Sample", "email": "noor@example.test", "date": "2026-12-12T08:15:00Z" }, "comment": "Updated On-call.md" } ] }
            """);

        var commit = await new GitClient(ado.Http).GetLastCommitAsync("Sample Project", _wiki.ToString("D"), "/How-we-work/On-call.md", "wikiMain");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/0f3c1d7a-4f0e-4f5e-9a53-6b2f7f0c1a01/commits"
            + "?searchCriteria.itemPath=%2FHow-we-work%2FOn-call.md&searchCriteria.itemVersion.version=wikiMain"
            + "&searchCriteria.itemVersion.versionType=branch&searchCriteria.$top=1&api-version=7.1");
        await Assert.That(commit!.Author!.Name).IsEqualTo("Noor Sample");
    }

    [Test]
    public async Task GetLastCommit_of_a_file_without_commits_is_null()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": 0, "value": [] }""");

        await Assert.That(await new GitClient(ado.Http).GetLastCommitAsync("Sample Project", "wiki", "/New.md", "wikiMain")).IsNull();
    }
}
