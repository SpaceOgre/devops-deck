using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Search;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>The web pages the app opens, for a project whose name has blanks and a letter outside ASCII.</summary>
public class ProjectAddressTests
{
    private const string Project = "https://dev.azure.com/contoso-test/Exempel%20p%C3%A5%20projekt/";

    [Test]
    public async Task Every_page_starts_from_the_project_s_address()
    {
        using var fixtures = new DefaultFixtures();
        var current = fixtures.Connection;
        var connection = new ActiveConnection(current.Http, "Exempel på projekt", current.ProjectId, current.Team, current.TeamId);
        var job = new Guid("0f0f0f0f-0000-4000-8000-000000000001");
        var step = new Guid("0f0f0f0f-0000-4000-8000-000000000002");
        var pr = Snapshot.Sample() with { Id = 4821, RepositoryWebUrl = null, Repository = "orders api" };

        Uri[] pages =
        [
            OpenPipelineRunInBrowser.Url(connection, 9101),
            PipelineRunRules.StepLogUrl(connection, 9101, job, null),
            PipelineRunRules.StepLogUrl(connection, 9101, job, step),
            RunPipelineRules.PipelinePage(connection, 51),
            OpenWorkItemInBrowser.Url(connection, 4102),
            OpenInBrowser.Url(connection, pr),
            OpenInBrowser.CommitUrl(connection, pr, "86f7e437faa5a7fce15d1ddcb9eaeaea377667b8")!,
            SearchText.Page(connection, "retry budget", "code"),
            SearchAddresses.File(connection, "orders api", "git", "/src/Retry.cs", "refs/heads/main")!,
        ];

        var host = new Uri(current.Organization.BaseUri.AbsoluteUri).AbsoluteUri;
        await Assert.That(pages.Select(p => p.AbsoluteUri.Replace(host, "https://dev.azure.com/contoso-test/", StringComparison.Ordinal))).IsEquivalentTo(
            (string[])[
                Project + "_build/results?buildId=9101",
                Project + "_build/results?buildId=9101&view=logs&j=0f0f0f0f-0000-4000-8000-000000000001",
                Project + "_build/results?buildId=9101&view=logs&j=0f0f0f0f-0000-4000-8000-000000000001&t=0f0f0f0f-0000-4000-8000-000000000002",
                Project + "_build?definitionId=51",
                Project + "_workitems/edit/4102",
                Project + "_git/orders%20api/pullrequest/4821",
                Project + "_git/orders%20api/commit/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8",
                Project + "_search?text=retry%20budget&type=code",
                Project + "_git/orders%20api?path=%2Fsrc%2FRetry.cs&version=GBmain",
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }
}
