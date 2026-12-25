using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>Pull requests and Pipelines over all projects in the real window: nothing cut at any width, and the keys and a click work over all rows.</summary>
public class AllProjectsWindowTests
{
    [Test]
    public async Task Rows_and_headings_say_their_project_at_every_width_and_a_click_and_the_keys_choose_over_all()
    {
        var found = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var app = new CopiedProjects();
            var (shell, window) = ShellWindow.Create(app.Test);
            shell.Start("sprints");
            window.Show();
            try
            {
                foreach (var (page, view) in new[] { ("pullrequests", "view:mine"), ("pullrequests", "view:all"), ("pipelines", "view:runs"), ("pipelines", "view:pipelines"), ("pipelines", "view:library") })
                {
                    var at = $"{page}, {view}";
                    shell.NavigateTo(page);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    Keys.Press(window, Key.D1, RawInputModifiers.Alt);
                    await shell.WhenIdleAsync();
                    if (CopiedProjects.MarkedIn(shell) != "All" || !shell.StartAction(view))
                    {
                        found.Add($"{at}: {CopiedProjects.MarkedIn(shell)} after Alt+1");
                        continue;
                    }

                    await shell.WhenIdleAsync();
                    foreach (var width in LayoutWidths.NamedOnly(900, 1440))
                    {
                        Layouts.ToWidth(window, width);
                        await Layouts.SettleAsync(window);
                        var list = List(window);
                        var right = Boxes.Of(list, window).Right + 0.5;
                        var chips = list.GetVisualDescendants().OfType<ProjectChip>().Where(c => c.IsEffectivelyVisible).ToList();
                        if (chips.Count < 2)
                        {
                            found.Add($"{at} at {width}: {chips.Count} chips");
                        }

                        // What else a row gives up when narrow is its own layout's (the rows' tests); the project never goes.
                        found.AddRange(chips.Where(c => c.Bounds.Width < 24 || Boxes.Of(c, window).Right > right).Select(c => $"{at} at {width}: {c.Text} is cut"));
                    }

                    Layouts.ToWidth(window, 1440);
                    await Layouts.SettleAsync(window);

                    // Through every row with J, one of both projects selected at a time; the last is the second project's.
                    var shown = (IPanePage)shell.CurrentPage!;
                    for (var (steps, last) = (0, (object?)null); steps < 200 && shown.MoveSelection(1) is { } row && !ReferenceEquals(row, last); steps++)
                    {
                        last = row;
                    }

                    await Layouts.SettleAsync(window);
                    var selected = List(window).GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsSelected && i.IsEffectivelyVisible).ToList();
                    if (selected.Count != 1 || Project(shell.CurrentPage) != "Copy 2")
                    {
                        found.Add($"{at}: {selected.Count} rows are highlighted at the end, of {Project(shell.CurrentPage)}");
                    }

                    // A click on a row of the first project.
                    foreach (var scroller in List(window).GetVisualDescendants().OfType<ScrollViewer>())
                    {
                        scroller.Offset = default;
                    }

                    await Layouts.SettleAsync(window);
                    var first = List(window).GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsEffectivelyVisible && i.DataContext is IPaneSubject or PipelineRowViewModel or LibraryRowViewModel)
                        .OrderBy(i => Boxes.Of(i, window).Top).First();
                    var middle = Boxes.Of(first, window).Center;
                    window.MouseDown(middle, MouseButton.Left);
                    window.MouseUp(middle, MouseButton.Left);
                    await Layouts.SettleAsync(window);
                    selected = [.. List(window).GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsSelected && i.IsEffectivelyVisible)];
                    if (selected.Count != 1 || !ReferenceEquals(selected[0].DataContext, first.DataContext) || Project(shell.CurrentPage) != "Sample Project")
                    {
                        found.Add($"{at}: a click on {Keys.Describe(first)} highlights {selected.Count} rows, of {Project(shell.CurrentPage)}");
                    }

                    // One project and back, with the keyboard in the list.
                    Keys.Press(window, Key.D3, RawInputModifiers.Alt);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    if (CopiedProjects.MarkedIn(shell) != "Copy 2" || !shell.Panes.IsListFocused || List(window).GetVisualDescendants().OfType<ProjectChip>().Any(c => c.IsEffectivelyVisible))
                    {
                        found.Add($"{at}: Alt+3 shows {CopiedProjects.MarkedIn(shell)}, the keys in {shell.Panes.Focused}");
                    }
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
    public async Task J_stops_on_Show_more_of_a_project_and_Enter_goes_on_in_it()
    {
        var found = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var app = new CopiedProjects();
            var (shell, window) = ShellWindow.Create(app.Test);
            shell.Start("pipelines");
            window.Show();
            try
            {
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.D1, RawInputModifiers.Alt);
                await shell.WhenIdleAsync();
                shell.StartAction("window:30");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var page = (PipelinesViewModel)shell.CurrentPage!;
                foreach (var panel in page.Panels)
                {
                    panel.Selection.SelectRow(panel.Completed[^1]);
                    await Layouts.SettleAsync(window);
                    shell.Panes.Focus(Pane.List);
                    await Layouts.SettleAsync(window);
                    Keys.Press(window, Key.J, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    if (!panel.CompletedMore.IsStop || window.FocusManager?.GetFocusedElement() is not Button { Tag: ShowMoreRow more } || more != panel.CompletedMore)
                    {
                        found.Add($"{panel.Connection.Project}: J goes to {Keys.Describe(window.FocusManager?.GetFocusedElement())}, a stop: {panel.CompletedMore.IsStop}");
                        continue;
                    }

                    // A refresh meanwhile chooses nothing.
                    shell.Refresh();
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    if (!panel.CompletedMore.IsStop || page.SubjectName is not null)
                    {
                        found.Add($"{panel.Connection.Project}: after F5 {page.SubjectName} is selected");
                    }

                    Keys.Press(window, Key.Enter, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    if (panel.Completed.Count != 100 || page.Panel != panel || panel.Detail.Selected != panel.Completed[50])
                    {
                        found.Add($"{panel.Connection.Project}: Enter shows {panel.Completed.Count} rows, {page.SubjectName} of {page.Panel.Connection.Project} selected");
                    }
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

    private static PaneFrame List(Window window) => window.GetVisualDescendants().OfType<PaneFrame>().First(f => f.Name == "ListFrame" && f.IsEffectivelyVisible);

    private static string Project(object? page) => page switch
    {
        PullRequestsViewModel pulls => pulls.Panel.Connection.Project,
        PipelinesViewModel { IsRunsView: true } runs => runs.Panel.Connection.Project,
        PipelinesViewModel { IsLibraryView: true } groups => groups.Library.Connection.Project,
        PipelinesViewModel pipelines => pipelines.PipelineList.Connection.Project,
        _ => "no page",
    };
}
