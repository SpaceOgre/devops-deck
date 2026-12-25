using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>The row that chooses the project, in the real window: in the same place on every page, by key and by click.</summary>
public class ProjectRowWindowTests
{
    private static readonly string[] _pages = ["home", "sprints", "releases", "deployments", "mergequeue", "pipelines", "pullrequests"];

    [Test]
    public async Task The_row_is_on_every_page_from_wide_to_narrow_and_its_key_and_a_click_choose()
    {
        var found = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var app = new CopiedProjects(4);
            var (shell, window) = ShellWindow.Create(app.Test);
            shell.Start();
            window.Show();
            try
            {
                foreach (var page in _pages)
                {
                    shell.NavigateTo(page, app.Projects[0]);
                    await shell.WhenIdleAsync();
                    foreach (var width in new[] { 1440d, LayoutWidths.WindowWideFrom(), 900 })
                    {
                        Layouts.ToWidth(window, width);
                        await Layouts.SettleAsync(window);
                        if (Row(window) is not { } row)
                        {
                            found.Add($"{page} at {width}: no row");
                            continue;
                        }

                        var pills = Pills(row);
                        var within = Boxes.Of(row, window);
                        if (pills.Count != (page == "home" ? 5 : 4))
                        {
                            found.Add($"{page} at {width}: {pills.Count} pills");
                        }

                        found.AddRange(pills.Where(p => !within.Contains(Boxes.Of(p, window)) || p.Bounds.Width < 20)
                            .Select(p => $"{page} at {width}: {AutomationProperties.GetName(p) ?? p.Content} is cut off"));
                    }

                    Layouts.ToWidth(window, 1440);
                    await Layouts.SettleAsync(window);
                    Keys.Press(window, Key.D4, RawInputModifiers.Alt);
                    await Layouts.SettleAsync(window);
                    Expect(found, $"{page}, Alt+4", shell, page, "Copy 3");

                    // The second project, the second pill but one after All.
                    var pill = Pills(Row(window)!)[page == "home" ? 2 : 1];
                    pill.Command?.Execute(pill.CommandParameter);
                    await Layouts.SettleAsync(window);
                    Expect(found, $"{page}, the pill", shell, page, "Copy 2");
                }
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(found).IsEmpty();
    }

    [Test]
    public async Task Why_a_page_is_left_out_in_a_project_stays_in_the_footer_once_the_start_page_has_the_focus()
    {
        var notice = await HeadlessApp.RunAsync(async () =>
        {
            using var two = new TwoProjects();
            using var test = two.Services();
            var (shell, window) = ShellWindow.Create(test);
            shell.Start("deployments");
            window.Show();
            try
            {
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.D3, RawInputModifiers.Alt);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                return $"{shell.CurrentPageKey}: {shell.Panes.Notice}";
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(notice).IsEqualTo("home: Billing Engine has no Deployments page: it needs a profile with a deployments section.");
    }

    [Test]
    public async Task With_one_project_no_page_shows_the_row_or_gives_it_room()
    {
        var found = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            foreach (var page in _pages)
            {
                shell.NavigateTo(page);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                found.AddRange(window.GetVisualDescendants().OfType<ProjectRow>()
                    .Where(r => r.Bounds.Height > 0).Select(r => $"{page}: a row of {r.Bounds.Height}"));
            }
        });

        await Assert.That(found).IsEmpty();
    }

    private static void Expect(List<string> found, string step, MainWindowViewModel shell, string page, string project)
    {
        if (shell.CurrentPageKey != page || CopiedProjects.MarkedIn(shell) != project)
        {
            found.Add($"{step}: {shell.CurrentPageKey} of {CopiedProjects.MarkedIn(shell)}");
        }
    }

    private static ProjectRow? Row(Window window) => window.GetVisualDescendants().OfType<ProjectRow>().SingleOrDefault(r => r.IsEffectivelyVisible);

    private static List<Button> Pills(ProjectRow row) => [.. row.GetVisualDescendants().OfType<Button>()];
}
