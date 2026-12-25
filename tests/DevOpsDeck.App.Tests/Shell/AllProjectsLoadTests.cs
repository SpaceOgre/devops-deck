using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// What a page over all projects asks for, each project as busy as the default fixtures' one: like My work
/// (<c>ProjectLoadTests</c>), the projects beside the first are read less often the more there are.
/// </summary>
public class AllProjectsLoadTests
{
    /// <summary>The most a minute with one of these pages shown over four projects; My work may take 140.</summary>
    private const int MostPerMinute = 60;

    [Test]
    [Arguments("pullrequests", "view:mine")]
    [Arguments("pullrequests", "view:all")]
    [Arguments("pipelines", "view:runs")]
    [Arguments("pipelines", "view:pipelines")]
    [Arguments("pipelines", "view:library")]
    public async Task Four_projects_stay_within_the_organisations_budget(string page, string view)
    {
        var one = await MeasureAsync(1, page, view);
        var two = await MeasureAsync(2, page, view);
        var four = await MeasureAsync(4, page, view);
        // F5 reads each project's list, and what the organisation has once (its people, the items of a batch) once.
        await Assert.That(two.Refresh).IsBetween(one.Refresh + 1, (one.Refresh * 2) + 2);
        await Assert.That(four.Refresh).IsBetween(two.Refresh + 1, (one.Refresh * 4) + 2);

        // Measured: 54 at most, where one project alone asks for 26.
        await Assert.That(two.PerMinute).IsLessThanOrEqualTo(four.PerMinute);
        await Assert.That(four.PerMinute).IsBetween(one.PerMinute, MostPerMinute);
    }

    // The requests of one F5, of a minute over ten (after as long, for every interval to have come round).
    private static async Task<(int Refresh, double PerMinute)> MeasureAsync(int count, string page, string view)
    {
        (int, double) measured = default;
        await OneThread.RunAsync(async () =>
        {
            using var app = new CopiedProjects(count);
            app.Shell.Start("sprints");
            app.Shell.NavigateTo(page);
            if (count > 1)
            {
                await Assert.That(app.Page.ChooseProject(1)).IsTrue();
            }

            await app.SettleAsync();
            await Assert.That(app.Shell.StartAction(view)).IsTrue();
            await app.SettleAsync();
            var before = app.Sent.Count;
            app.Shell.Refresh();
            await app.SettleAsync();
            var refresh = app.Sent.Count - before;
            await PassAsync(app);
            before = app.Sent.Count;
            await PassAsync(app);
            measured = (refresh, (app.Sent.Count - before) / 10.0);
        });
        return measured;
    }

    private static async Task PassAsync(CopiedProjects app)
    {
        for (var i = 0; i < 40; i++)
        {
            app.Test.Time.Advance(TimeSpan.FromSeconds(15));
            await app.SettleAsync();
        }
    }
}
