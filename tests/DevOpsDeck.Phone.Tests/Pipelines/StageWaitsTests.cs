using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Pipelines;

/// <summary>Which stage waits for which, on a run's page of the phone: one read of its YAML, and nothing said without it.</summary>
public sealed class StageWaitsTests
{
    private readonly WatchedPhone _watched = new();

    private IEnumerable<string> OfYaml => _watched.Asked.Where(a => a.EndsWith("/logs/1", StringComparison.Ordinal));

    [Test]
    public async Task A_run_reads_its_YAML_once_and_knows_which_stage_waits_for_which()
    {
        using var phone = _watched.Open();
        var run = phone.Session.Run(9200);

        await run.OpenAsync();
        await run.OpenAsync();
        await run.RefreshAsync();

        var names = run.Shown!.Stages!.Select(s => s.Name).ToList();
        await Assert.That(run.Graph!.After(names.IndexOf("Deploy to Prod"), names)).IsEqualTo("after Smoke tests and Deploy to Demo");
        await Assert.That(run.Graph.Lanes().Fits).IsTrue();
        await Assert.That(OfYaml.Count()).IsEqualTo(1);
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task A_run_whose_YAML_does_not_fit_or_is_not_there_has_its_stages_as_before()
    {
        using var phone = _watched.Open();
        foreach (var id in new[] { 9121, 9113 })
        {
            var run = phone.Session.Run(id);
            await run.OpenAsync();

            await Assert.That(run.Graph).IsNull();
            await Assert.That(run.Stages.Trouble).IsNull();
            await Assert.That(run.Shown!.Stages).IsNotEmpty();
        }

        await Assert.That(phone.Unanswered).IsEmpty();
    }
}
