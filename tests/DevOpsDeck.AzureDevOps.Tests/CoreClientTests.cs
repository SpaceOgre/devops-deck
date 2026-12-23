using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class CoreClientTests
{
    [Test]
    public async Task GetConnectionData_calls_connectionData_with_a_preview_version()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("connectionData.json");

        await new CoreClient(ado.Http).GetConnectionDataAsync();

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/contoso-test/_apis/connectionData?api-version=7.1-preview.1");
    }

    [Test]
    public async Task GetConnectionData_maps_the_signed_in_identity()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("connectionData.json");

        var data = await new CoreClient(ado.Http).GetConnectionDataAsync();

        var user = data.AuthenticatedUser;
        await Assert.That(user.Id).IsEqualTo(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001"));
        await Assert.That(user.DisplayName).IsEqualTo("Test User");
        await Assert.That(user.UniqueName).IsEqualTo("test.user@example.test");
        await Assert.That(user.SubjectDescriptor).IsEqualTo("aad.ZmFrZS1zdWJqZWN0LWRlc2NyaXB0b3I");
        await Assert.That(user.IsActive).IsTrue();
        await Assert.That(data.AuthorizedUser!.DisplayName).IsEqualTo("Testy");
        await Assert.That(data.AuthorizedUser.UniqueName).IsNull();
        await Assert.That(data.InstanceId).IsEqualTo(Guid.Parse("0a1b2c3d-0000-4000-8000-0000000000f1"));
        await Assert.That(data.DeploymentType).IsEqualTo("hosted");
    }

    [Test]
    public async Task ListProjects_pages_and_maps()
    {
        var ado = new TestAdo("https://contoso-test.visualstudio.com");
        ado.Handler
            .RespondFixture("projects-page1.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "next-page"))
            .RespondFixture("projects-page2.json");

        var projects = new List<TeamProjectReference>();
        await foreach (var project in new CoreClient(ado.Http).ListProjectsAsync())
        {
            projects.Add(project);
        }

        await Assert.That(ado.Handler.Requests[0].Uri.AbsoluteUri).IsEqualTo("https://contoso-test.visualstudio.com/_apis/projects?api-version=7.1");
        await Assert.That(ado.Handler.Requests[1].Uri.AbsoluteUri)
            .IsEqualTo("https://contoso-test.visualstudio.com/_apis/projects?continuationToken=next-page&api-version=7.1");

        await Assert.That(projects.Count).IsEqualTo(3);
        var first = projects[0];
        await Assert.That(first.Id).IsEqualTo(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000101"));
        await Assert.That(first.Name).IsEqualTo("Sample Project");
        await Assert.That(first.Description).IsEqualTo("An invented project for tests");
        await Assert.That(first.State).IsEqualTo(ProjectState.WellFormed);
        await Assert.That(first.Visibility).IsEqualTo(ProjectVisibility.Private);
        await Assert.That(first.Revision).IsEqualTo(41);
        await Assert.That(first.LastUpdateTime).IsEqualTo(new DateTimeOffset(2026, 10, 1, 8, 30, 0, 123, TimeSpan.Zero));
        await Assert.That(projects[1].Name).IsEqualTo("Projekt Ödla");
        await Assert.That(projects[1].State).IsEqualTo(ProjectState.CreatePending);
        await Assert.That(projects[1].Visibility).IsEqualTo(ProjectVisibility.Organization);
        await Assert.That(projects[2].State).IsEqualTo(ProjectState.Unknown);
        await Assert.That(projects[2].Visibility).IsEqualTo(ProjectVisibility.Public);
        await Assert.That(projects[2].LastUpdateTime).IsNull();
    }

    [Test]
    public async Task ListTeams_escapes_the_project_and_maps()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("teams.json");

        var teams = new List<WebApiTeam>();
        await foreach (var team in new CoreClient(ado.Http).ListTeamsAsync("Projekt Ödla #1"))
        {
            teams.Add(team);
        }

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/contoso-test/_apis/projects/Projekt%20%C3%96dla%20%231/teams?$top=100&$skip=0&api-version=7.1");
        await Assert.That(teams.Count).IsEqualTo(2);
        await Assert.That(teams[0].Name).IsEqualTo("Åland Team");
        await Assert.That(teams[0].Id).IsEqualTo(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000201"));
        await Assert.That(teams[0].ProjectId).IsEqualTo(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000101"));
        await Assert.That(teams[0].ProjectName).IsEqualTo("Sample Project");
        await Assert.That(teams[0].Description).IsEqualTo("The team with a non-ASCII name");
    }

    [Test]
    public async Task ListTeams_can_ask_for_my_teams_only()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("teams.json");

        await foreach (var _ in new CoreClient(ado.Http).ListTeamsAsync("Sample Project", mine: true))
        {
        }

        await Assert.That(ado.SingleRequest.Uri.Query).IsEqualTo("?$mine=true&$top=100&$skip=0&api-version=7.1");
    }

    [Test]
    public async Task ListTeamMembers_asks_one_page_of_the_team_and_maps_the_identities()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":1,"value":[{"isTeamAdmin":true,"identity":{"id":"0a1b2c3d-0000-4000-8000-000000000001","displayName":"Test User","descriptor":"aad.x","isContainer":false}}]}""");

        var members = await new CoreClient(ado.Http).ListTeamMembersAsync("Sample Project", "Team #1", 500, CancellationToken.None);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/contoso-test/_apis/projects/Sample%20Project/teams/Team%20%231/members?$top=500&api-version=7.1");
        await Assert.That(members.Single().Identity!.DisplayName).IsEqualTo("Test User");
    }
}
