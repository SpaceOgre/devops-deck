using System.Net;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>The palette's search over several projects: one request to each at its own address, and every result its project's.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PaletteSearchProjectsTests
{
    [Test]
    public async Task Each_project_is_searched_once_at_its_own_address_and_every_row_names_it()
    {
        using var app = new CopiedProjects(4);
        app.Shell.Start("sprints");
        await app.SettleAsync();
        var before = app.Sent.Count;
        await SearchAsync(app.Shell, "invoice");

        var sent = app.Sent.Skip(before).Where(s => s.Uri.Contains("/_apis/search/", StringComparison.Ordinal)).ToList();
        await Assert.That(sent.Count).IsEqualTo(3 * 4);
        foreach (var (project, number) in app.Projects.Select((p, i) => (p, i + 1)))
        {
            var own = sent.Where(s => s.Uri.StartsWith($"https://almsearch.dev.azure.com/fabrikam-sample/{Uri.EscapeDataString(project.Project)}/_apis/search/", StringComparison.Ordinal)).ToList();
            await Assert.That(own.Count).IsEqualTo(3).Because(project.Project);

            // Nothing of another project in what is sent.
            await Assert.That(app.Projects.Where(p => p != project).Any(p => own.Any(s => s.Body.Contains(p.Project, StringComparison.Ordinal)))).IsFalse();
            await Assert.That(own.Select(s => s.Project).Distinct()).IsEquivalentTo([number]);
        }

        // Three groups, one heading each; a group's rows are three of each project at most and the way to the rest.
        var palette = app.Shell.Palette;
        await Assert.That(palette.Rows.OfType<PaletteHeading>().Select(h => h.Text)).IsEquivalentTo(["Work items", "Code", "Wiki pages"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        foreach (var entry in palette.Rows.OfType<PaletteEntry>())
        {
            await Assert.That(app.Projects.Count(p => entry.Detail == p.Project || entry.Detail!.StartsWith(p.Project + " · ", StringComparison.Ordinal))).IsEqualTo(1).Because(entry.Label);
        }

        await Assert.That(palette.Rows.OfType<PaletteEntry>().Count(e => e.Label.StartsWith('#'))).IsEqualTo(3 * 4);
        await Assert.That(palette.Rows.OfType<PaletteEntry>().Count(e => e.Label == "All work items in the browser")).IsEqualTo(4);
    }

    [Test]
    public async Task A_result_opens_in_its_own_project_beside_and_in_the_browser()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("deployments");
        await app.SettleAsync();
        foreach (var project in app.Projects)
        {
            foreach (var isInBrowser in new[] { false, true })
            {
                await SearchAsync(app.Shell, "invoice");
                var palette = app.Shell.Palette;
                palette.Current = palette.Rows.OfType<PaletteEntry>().First(e => e.Label.StartsWith("#4101 ", StringComparison.Ordinal) && e.Detail!.StartsWith(project.Project, StringComparison.Ordinal));
                palette.RunSelected(inBrowser: isInBrowser);
                if (isInBrowser)
                {
                    await Assert.That(app.Test.Launcher.Opened[^1].AbsoluteUri).IsEqualTo($"https://dev.azure.com/fabrikam-sample/{Uri.EscapeDataString(project.Project)}/_workitems/edit/4101");
                }
                else
                {
                    await Assert.That(app.Shell.SidePane.Tabs[^1].Tab.Connection).IsSameReferenceAs(project);
                    await app.SettleAsync();
                }
            }

            await SearchAsync(app.Shell, "invoice");
            var all = app.Shell.Palette.Rows.OfType<PaletteEntry>().First(e => e.Label.StartsWith("All ", StringComparison.Ordinal) && e.Detail == project.Project);
            app.Shell.Palette.Current = all;
            app.Shell.Palette.RunSelected();
            await Assert.That(app.Test.Launcher.Opened[^1].AbsoluteUri).StartsWith($"https://dev.azure.com/fabrikam-sample/{Uri.EscapeDataString(project.Project)}/");
        }
    }

    [Test]
    public async Task The_project_shown_comes_first()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("sprints");
        await app.OpenAsync("sprints", 2);
        await SearchAsync(app.Shell, "invoice");

        await Assert.That(app.Shell.Palette.Rows.OfType<PaletteEntry>().First().Detail).StartsWith("Copy 2 · ");
    }

    [Test]
    public async Task A_slow_project_holds_up_no_other_and_one_that_fails_says_so_by_itself()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("sprints");
        await app.SettleAsync();
        var release = new TaskCompletionSource();
        app.Hold = (project, uri) => project == 2 && uri.Contains("/_apis/search/", StringComparison.Ordinal) ? release.Task : null;
        app.Shell.OpenPalette();
        var palette = app.Shell.Palette;
        await Assert.That(palette.EnterSearch("invoice")).IsTrue();
        await Assert.That(Notes(palette)).IsEquivalentTo(["Searching…", "Searching…", "Searching…"]);
        await Wait.UntilAsync(() => palette.Rows.OfType<PaletteEntry>().Any(e => e.Label.StartsWith("Invoice export", StringComparison.Ordinal)), "the first project's results");
        await Assert.That(Notes(palette).Distinct()).IsEquivalentTo(["Copy 2: Searching…"]);

        // Its place in the list stays as the other's results come in.
        var chosen = palette.Current;
        await Assert.That(chosen).IsNotNull();
        release.SetException(new HttpRequestException("no network", null, HttpStatusCode.BadGateway));
        await palette.ResultsLoaded;
        await Assert.That(palette.Current).IsSameReferenceAs(chosen);
        await Assert.That(Notes(palette).Count).IsEqualTo(3);
        await Assert.That(Notes(palette).All(n => n.StartsWith("Copy 2: Could not search", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task What_every_project_says_is_said_once()
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start("sprints");
        await app.SettleAsync();
        await SearchAsync(app.Shell, "nothing has this");

        await Assert.That(Notes(app.Shell.Palette)).IsEquivalentTo(["No results", "No results", "No results"]);
    }

    private static List<string> Notes(PaletteViewModel palette) => [.. palette.Rows.OfType<PaletteNote>().Select(n => n.Text)];

    private static async Task SearchAsync(MainWindowViewModel shell, string text)
    {
        shell.OpenPalette();
        await Assert.That(shell.Palette.EnterSearch(text)).IsTrue();
        await shell.Palette.ResultsLoaded;
    }
}
