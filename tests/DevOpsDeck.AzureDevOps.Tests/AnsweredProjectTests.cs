using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>A pull request or run read by id is the asked project's, or refused.</summary>
public class AnsweredProjectTests
{
    [Test]
    public async Task Another_projects_pull_request_read_by_id_is_refused()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"pullRequestId":12,"repository":{"id":"00000000-0000-0000-0000-000000000001","project":{"id":"00000000-0000-0000-0000-000000000002","name":"Other"}}}""");

        var error = await Assert.That(() => new GitClient(ado.Http).GetPullRequestAsync("Sample Project", 12)).Throws<AdoApiException>();

        await Assert.That(error!.Kind).IsEqualTo(AdoErrorKind.OtherProject);
        await Assert.That(error.Message).IsEqualTo("Pull request 12 is in Other, another project. Open it in the browser.");
    }

    [Test]
    public async Task Another_projects_run_read_by_id_is_refused_and_the_own_one_taken()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"id":7,"project":{"id":"00000000-0000-0000-0000-000000000002","name":"Other"}}""");
        ado.Handler.RespondJson("""{"id":8,"project":{"id":"00000000-0000-0000-0000-000000000003","name":"sample project"}}""");
        var builds = new BuildClient(ado.Http);

        var error = await Assert.That(() => builds.GetRunAsync("Sample Project", 7)).Throws<AdoApiException>();

        await Assert.That(error!.Kind).IsEqualTo(AdoErrorKind.OtherProject);
        await Assert.That((await builds.GetRunAsync("Sample Project", 8)).Id).IsEqualTo(8);
    }

    [Test]
    public async Task Runs_read_by_their_ids_leave_out_another_projects_and_keep_a_renamed_own_one()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":2,"value":[{"id":7,"project":{"id":"00000000-0000-0000-0000-000000000002","name":"Other"}},{"id":8,"project":{"id":"00000000-0000-0000-0000-000000000003","name":"Renamed"}}]}""");
        var builds = new BuildClient(ado.Http, Guid.Parse("00000000-0000-0000-0000-000000000003"));

        var runs = await builds.ListRunsByIdAsync("Sample Project", [7, 8]);

        await Assert.That(runs.Select(r => r.Id)).IsEquivalentTo([8]);
    }

    [Test]
    public async Task The_saved_name_on_another_projects_id_is_refused()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"id":7,"project":{"id":"00000000-0000-0000-0000-000000000002","name":"Sample Project"}}""");
        var builds = new BuildClient(ado.Http, Guid.Parse("00000000-0000-0000-0000-000000000003"));

        var error = await Assert.That(() => builds.GetRunAsync("Sample Project", 7)).Throws<AdoApiException>();

        await Assert.That(error!.Kind).IsEqualTo(AdoErrorKind.OtherProject);
    }

    [Test]
    public async Task A_renamed_projects_pull_request_is_taken_by_the_projects_id()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"pullRequestId":12,"repository":{"id":"00000000-0000-0000-0000-000000000001","project":{"id":"00000000-0000-0000-0000-000000000003","name":"Renamed"}}}""");

        var pr = await new GitClient(ado.Http, Guid.Parse("00000000-0000-0000-0000-000000000003")).GetPullRequestAsync("Sample Project", 12);

        await Assert.That(pr.PullRequestId).IsEqualTo(12);
    }
}
