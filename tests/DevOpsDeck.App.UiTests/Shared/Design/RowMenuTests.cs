using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>No row of any list's right-click menu does nothing: each copies or opens something.</summary>
public class RowMenuTests
{
    private static readonly TourStop[] _stops =
    [
        new("home", "home"),
        new("pull requests, mine", "pullrequests", "view:mine"),
        new("pull requests, all", "pullrequests", "view:all"),
        new("merge queue", "mergequeue"),
        new("runs", "pipelines", "view:runs", "scope:everyone"),
        new("pipelines", "pipelines", "view:pipelines"),
        new("library", "pipelines", "view:library"),
        new("deployments", "deployments"),
        new("releases", "releases"),
        new("sprints", "sprints", "view:sprints"),
        new("backlog", "sprints", "view:backlog"),
        new("plan", "sprints", "view:plan"),
        new("wiki", "wiki"),
    ];

    // Alt+1: the lists of all projects together, where the page has them.
    private static readonly TourStop[] _ofAllProjects =
    [
        new("home, all projects", "home"),
        new("pull requests, all projects", "pullrequests"),
        new("runs, all projects", "pipelines", "view:runs", "scope:everyone"),
        new("pipelines, all projects", "pipelines", "view:pipelines"),
    ];

    [Test]
    public async Task Every_row_of_every_lists_menu_does_something()
    {
        var problems = await ShellWindow.RunAsync((window, shell, test, found) => Check(window, shell, test, _stops, false, found));

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task So_does_every_row_of_the_lists_of_all_projects()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var two = new TwoProjects();
            using var test = two.Services();
            var (shell, window) = ShellWindow.Create(test);
            shell.Start(MainWindowViewModel.HomePage);
            window.Show();
            try
            {
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                await Check(window, shell, test, _ofAllProjects, true, found);
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    // One window: each stop names itself in what it reports, and a stop without a row is reported too.
    private static async Task Check(MainWindow window, MainWindowViewModel shell, TestServices test, TourStop[] stops, bool allProjects, List<string> found)
    {
        foreach (var stop in stops)
        {
            shell.NavigateTo(stop.Page);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            foreach (var action in stop.Actions)
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            // Every row of every list that is shown.
            var rows = window.GetVisualDescendants().OfType<ListBox>()
                .Where(list => list.IsEffectivelyVisible && ListSelection.GetRows(list) is not null)
                .SelectMany(list => list.GetRealizedContainers().OfType<ListBoxItem>()
                    .Where(row => row.IsEffectivelyVisible && row.IsEffectivelyEnabled && row.Focusable)
                    .Select(row => (Row: row, Kind: row.DataContext!.GetType().Name)))
                .ToList();
            if (rows.Count == 0)
            {
                found.Add($"{stop.Name}: no list with rows");
            }

            foreach (var (row, kind) in rows)
            {
                row.RaiseEvent(new ContextRequestedEventArgs());
                await Layouts.SettleAsync(window);
                var menu = MenuKeys.MenuOf(window.FocusManager?.GetFocusedElement())
                    ?? window.GetVisualDescendants().OfType<ContextMenu>().FirstOrDefault();
                if (menu is null)
                {
                    found.Add($"{stop.Name}, {kind}: no menu");
                    continue;
                }

                // Only Plan's rows do not show by being selected, so only their menu opens them beside, and first.
                var headers = menu.Items.OfType<MenuItem>().Select(i => (string)i.Header!).ToList();
                if (headers.Contains(RowContextMenu.OpenBesideHeader) != (kind == nameof(PlanRow))
                    || headers.IndexOf(RowContextMenu.OpenBesideHeader) > 0)
                {
                    found.Add($"{stop.Name}, {kind}: the menu is {string.Join(", ", headers)}");
                }

                foreach (var entry in menu.Items.OfType<MenuItem>())
                {
                    test.Clipboard.Copied.Clear();
                    test.Launcher.Opened.Clear();
                    entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    if ((string)entry.Header! == RowContextMenu.OpenBesideHeader)
                    {
                        var title = ((PlanRow)row.DataContext!).Item.Title;
                        if (shell.SidePane.ActiveTab?.Title != title)
                        {
                            found.Add($"{stop.Name}, {kind}: Open beside opened {shell.SidePane.ActiveTab?.Title ?? "nothing"}, not {title}");
                        }

                        shell.SidePane.CloseAll();
                        await Layouts.SettleAsync(window);
                        continue;
                    }

                    var opens = (string)entry.Header! == "Open in browser";
                    if ((opens ? test.Launcher.Opened.Count : test.Clipboard.Copied.Count) != 1)
                    {
                        found.Add($"{stop.Name}, {kind}: {entry.Header} did nothing ({(row.DataContext as DevOpsDeck.App.Shared.Panes.IPaneSubject)?.Ref})");
                    }
                }

                menu.Close();
                await Layouts.SettleAsync(window);
            }
        }
    }
}
