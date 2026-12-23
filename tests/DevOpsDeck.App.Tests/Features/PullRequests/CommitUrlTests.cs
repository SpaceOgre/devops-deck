using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>A commit's page and the pull request's commits page: the web's own address forms, built from ids.</summary>
public class CommitUrlTests
{
    [Test]
    public async Task A_commit_s_page_is_in_its_repository_and_the_commits_page_on_the_pull_request()
    {
        using var fixtures = new DefaultFixtures();
        var pr = Snapshot.Sample() with { Id = 4821, RepositoryWebUrl = null, Repository = "orders api" };
        const string id = "86F7E437FAA5A7FCE15D1DDCB9EAEAEA377667B8";

        var commit = OpenInBrowser.CommitUrl(fixtures.Connection, pr, id)!;
        await Assert.That(commit.AbsoluteUri).EndsWith("/_git/orders%20api/commit/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8");
        await Assert.That(OpenInBrowser.CommitsUrl(fixtures.Connection, pr).AbsoluteUri).EndsWith("/_git/orders%20api/pullrequest/4821?_a=commits");

        var web = pr with { RepositoryWebUrl = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/" };
        await Assert.That(OpenInBrowser.CommitUrl(fixtures.Connection, web, id)!.AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/commit/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8");
    }

    [Test]
    [Arguments("")]
    [Arguments("86f7e437")]
    [Arguments("86f7e437faa5a7fce15d1ddcb9eaeaea377667bz")]
    [Arguments("../../_admin/86f7e437faa5a7fce15d1ddcb9ea")]
    public async Task An_id_that_is_not_40_hex_digits_gives_no_address(string id)
    {
        using var fixtures = new DefaultFixtures();
        await Assert.That(OpenInBrowser.CommitUrl(fixtures.Connection, Snapshot.Sample(), id)).IsNull();
    }
}
