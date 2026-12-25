using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The app with another invented team (fixtures/other-team): another process, one sprint at a time and no profile. Every
/// page and pane opens and every request it makes is one that project answers.
/// </summary>
public class OtherTeamTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Every_page_and_pane_opens_and_asks_only_for_what_the_project_has(bool fiveEnvironments)
    {
        var stops = fiveEnvironments ? OtherTeamTour.EnvironmentStops : OtherTeamTour.Stops;
        using var fixtures = new DefaultFixtures(otherTeam: true, fiveEnvironments: fiveEnvironments);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        var check = new RefreshCheck(fixtures, test, shell, async () => await Task.Yield());
        shell.Start(MainWindowViewModel.HomePage);
        await check.WaitAsync("the start");

        var found = new List<string>();
        var visited = 0;
        var unmapped = 0;
        foreach (var stop in stops)
        {
            shell.NavigateTo(stop.Page);
            await check.WaitAsync(stop.Name);
            foreach (var action in stop.Actions)
            {
                if (!shell.StartAction(action))
                {
                    found.Add($"{stop.Name}: {action} did nothing");
                }

                await check.WaitAsync($"{stop.Name}, {action}");
            }

            if (shell.CurrentPageKey != stop.Page)
            {
                found.Add($"{stop.Name}: the page is {shell.CurrentPageKey}");
            }

            if (stop.OverThePage)
            {
                // Some read what they say first.
                await Wait.UntilAsync(() => OtherTeamTour.HasDialog(shell), $"{stop.Name} is open");
            }

            if (OtherTeamTour.HasDialog(shell) != stop.OverThePage)
            {
                found.Add($"{stop.Name}: {(stop.OverThePage ? "nothing opened over the page" : "something is open over the page")}");
            }

            found.AddRange(fixtures.Handler.Unmapped.Skip(unmapped).Select(r => $"{stop.Name}: {r}"));
            unmapped = fixtures.Handler.Unmapped.Count;
            OtherTeamTour.CloseDialogs(shell);
            await check.WaitAsync($"{stop.Name}, closed");
            visited++;
        }

        await Assert.That(found).IsEmpty();
        await Assert.That(visited).IsEqualTo(stops.Count);

        // The first team's project has sprints, a repository, a pipeline and a branch of the same names: none of it is asked for.
        using var first = new DefaultFixtures();
        var other = first.Connection;
        await Assert.That(fixtures.Requests.Where(r => Uri.UnescapeDataString(r) is var asked
            && (asked.Contains(other.Project, StringComparison.OrdinalIgnoreCase) || asked.Contains(other.ProjectId.ToString(), StringComparison.OrdinalIgnoreCase)))).IsEmpty();
    }
}
