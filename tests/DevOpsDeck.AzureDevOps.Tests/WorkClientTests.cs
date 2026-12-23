using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class WorkClientTests
{
    [Test]
    public async Task ListTeamIterations_escapes_project_and_team()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("iterations.json");

        await new WorkClient(ado.Http).ListTeamIterationsAsync("Sample Project", "Åland Team");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/%C3%85land%20Team/_apis/work/teamsettings/iterations?api-version=7.1");
    }

    [Test]
    public async Task ListTeamIterations_escapes_characters_that_would_change_the_path()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("iterations.json");

        await new WorkClient(ado.Http).ListTeamIterationsAsync("a/b", "x?y#z%");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/a%2Fb/x%3Fy%23z%25/_apis/work/teamsettings/iterations?api-version=7.1");
    }

    [Test]
    public async Task ListTeamIterations_maps_dates_and_time_frames()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("iterations.json");

        var iterations = await new WorkClient(ado.Http).ListTeamIterationsAsync("Sample Project", "Åland Team");

        await Assert.That(iterations.Count).IsEqualTo(4);

        var past = iterations[0];
        await Assert.That(past.Id).IsEqualTo(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000301"));
        await Assert.That(past.Name).IsEqualTo("Sprint 7");
        await Assert.That(past.Path).IsEqualTo(@"Sample Project\Release 1\Sprint 7");
        await Assert.That(past.Url).StartsWith("https://dev.azure.com/fabrikam-test/");
        await Assert.That(past.Attributes!.StartDate).IsEqualTo(new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(past.Attributes.FinishDate).IsEqualTo(new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(past.Attributes.TimeFrame).IsEqualTo(IterationTimeFrame.Past);

        // A number instead of a name, and a date without an offset (read as UTC).
        await Assert.That(iterations[1].Attributes!.TimeFrame).IsEqualTo(IterationTimeFrame.Current);
        await Assert.That(iterations[1].Attributes!.StartDate).IsEqualTo(new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero));

        await Assert.That(iterations[2].Attributes!.TimeFrame).IsEqualTo(IterationTimeFrame.Future);

        var undated = iterations[3].Attributes!;
        await Assert.That(undated.StartDate).IsNull();
        await Assert.That(undated.FinishDate).IsNull();
        await Assert.That(undated.TimeFrame).IsEqualTo(IterationTimeFrame.Unknown);
    }

    [Test]
    public async Task GetTeamFieldValues_reads_the_team_area_paths()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("teamfieldvalues.json");

        var values = await new WorkClient(ado.Http).GetTeamFieldValuesAsync("Sample Project", "Åland Team");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/%C3%85land%20Team/_apis/work/teamsettings/teamfieldvalues?api-version=7.1");
        await Assert.That(values.Field!.ReferenceName).IsEqualTo("System.AreaPath");
        await Assert.That(values.DefaultValue).IsEqualTo(@"Sample Project\Web");
        await Assert.That(values.Values!.Count).IsEqualTo(2);
        await Assert.That(values.Values[0].IncludeChildren).IsTrue();
        await Assert.That(values.Values[1].Value).IsEqualTo(@"Sample Project\Shared");
        await Assert.That(values.Values[1].IncludeChildren).IsFalse();
    }
}
