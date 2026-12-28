using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.SidePane;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using SettingsViewModel = DevOpsDeck.App.Features.Settings.SettingsViewModel;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>The row that chooses the project, in the real window: in the same place on every page, by key and by click.</summary>
public class ProjectRowWindowTests
{
    private static readonly string[] _toFullPage = ["view:all", "select-pull-request:4821", "open-file:/src/Export/RetryBudget.cs", "full-page-diff"];

    private static readonly string[] _pages = ["home", "sprints", "releases", "deployments", "mergequeue", "pipelines", "pullrequests", "wiki"];

    private static readonly string[] _profileViews = ["profile:back", "profile:edit:environments", "profile:edit:deployments", "profile:json"];

    // Their row begins with "All".
    private static readonly string[] _pagesOfAll = ["home", "pipelines", "pullrequests"];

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
                        if (pills.Count != (_pagesOfAll.Contains(page) ? 5 : 4))
                        {
                            found.Add($"{page} at {width}: {pills.Count} pills");
                        }

                        var chosen = pills.Where(p => ControlAutomationPeer.CreatePeerForElement(p).GetProvider<ISelectionItemProvider>()?.IsSelected == true).ToList();
                        if (chosen.Count != 1 || AutomationProperties.GetName(chosen[0])?.StartsWith(page == "home" ? "All" : "Sample Project", StringComparison.Ordinal) != true)
                        {
                            found.Add($"{page} at {width}: a screen reader hears {chosen.Count} chosen");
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
                    var pill = Pills(Row(window)!)[_pagesOfAll.Contains(page) ? 2 : 1];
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
    public async Task Team_profile_has_its_own_row_over_the_summary_the_forms_and_the_JSON()
    {
        var found = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var app = new CopiedProjects(3);
            var (shell, window) = ShellWindow.Create(app.Test);
            shell.Start("settings");
            window.Show();
            try
            {
                await Layouts.SettleAsync(window);
                if (Row(window) is { Bounds.Height: > 0 } && IsShown(Row(window)!))
                {
                    found.Add("a row on General");
                }

                shell.StartAction("tab:profile");
                await Layouts.SettleAsync(window);
                Pills(Row(window)!)[0].Focus();
                foreach (var view in _profileViews)
                {
                    shell.StartAction(view);
                    foreach (var width in new[] { 1440d, 900 })
                    {
                        Layouts.ToWidth(window, width);
                        await Layouts.SettleAsync(window);
                        if (Row(window) is not { } row || !IsShown(row) || Pills(row).Count != 3)
                        {
                            found.Add($"{view} at {width}: no row of three");
                            continue;
                        }

                        var within = Boxes.Of(row, window);
                        found.AddRange(Pills(row).Where(p => !within.Contains(Boxes.Of(p, window))).Select(p => $"{view} at {width}: {AutomationProperties.GetName(p)} is cut off"));
                    }
                }

                // The keys work as on the pages, also when the button pressed last went away with the focus; the pages keep their project.
                var back = window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Command == ((SettingsViewModel)shell.CurrentPage!).Profile.BackCommand);
                back.Focus();
                back.Command!.Execute(null);
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.D3, RawInputModifiers.Alt);
                await Layouts.SettleAsync(window);
                Expect(found, "Alt+3", shell, "settings", "Copy 2");
                if (app.Test.Services.Shown.Connection?.Project != "Sample Project")
                {
                    found.Add("the pages show another project");
                }

                shell.StartAction("profile:remove:versioning");
                await Layouts.SettleAsync(window);
                if (Pills(Row(window)!).Count(p => p.IsEffectivelyEnabled) != 1)
                {
                    found.Add("with changes that are not applied the others can be chosen");
                }

                Keys.Press(window, Key.D4, RawInputModifiers.Alt);
                await Layouts.SettleAsync(window);
                Expect(found, "Alt+4 with changes", shell, "settings", "Copy 2");
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(found).IsEmpty();

        static bool IsShown(Control row) => row.IsEffectivelyVisible && row.Bounds.Height > 0;
    }

    [Test]
    public async Task A_project_chosen_from_the_side_pane_gives_its_list_the_selection_and_the_keyboard()
    {
        var found = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var app = new CopiedProjects(3);
            var (shell, window) = ShellWindow.Create(app.Test);
            shell.Start("pipelines");
            window.Show();
            try
            {
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                shell.OpenBeside(app.Projects[0].Item("workitem", "4101"));
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);

                // The first time the page is new, the second time it was kept.
                foreach (var (key, project) in new[] { (Key.D3, "Copy 2"), (Key.D2, "Sample Project"), (Key.D3, "Copy 2") })
                {
                    shell.Panes.Focus(Pane.Side);
                    await Layouts.SettleAsync(window);
                    if (!IsIn<SidePaneView>(window))
                    {
                        found.Add($"before {project}: the keyboard is not in the side pane");
                    }

                    Keys.Press(window, key, RawInputModifiers.Alt);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    Expect(found, $"Alt+{key} beside", shell, "pipelines", project);
                    var page = (IPanePage)shell.CurrentPage!;
                    var before = page.SubjectName;
                    if (!shell.Panes.IsListFocused || !IsIn<PipelinesView>(window) || before is null)
                    {
                        found.Add($"{project}: {shell.Panes.Focused} has the keys, {window.FocusManager?.GetFocusedElement()} the keyboard, {before ?? "nothing"} is selected");
                    }

                    Keys.Press(window, Key.J, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    if (page.SubjectName == before)
                    {
                        found.Add($"{project}: J moves nothing");
                    }
                }

                // Over an item in the main area the keys say why they do nothing, and the page stays.
                shell.SidePane.Main.Move(shell.SidePane.Tabs[^1]);
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.D2, RawInputModifiers.Alt);
                await Layouts.SettleAsync(window);
                Expect(found, "over an item", shell, "pipelines", "Copy 2");
                if (shell.Panes.Notice?.StartsWith("Alt+2 chooses the page's project, and ", StringComparison.Ordinal) != true)
                {
                    found.Add($"over an item: {shell.Panes.Notice ?? "not a word"}");
                }

                // Nor under a full-page diff.
                shell.NavigateTo("pullrequests");
                foreach (var action in _toFullPage)
                {
                    await Layouts.UntilAsync(window, () => shell.StartAction(action), action);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                if (!shell.Panes.IsExpanded)
                {
                    found.Add("no full-page diff");
                }

                Keys.Press(window, Key.D2, RawInputModifiers.Alt);
                await Layouts.SettleAsync(window);
                Expect(found, "under a full-page diff", shell, "pullrequests", "Copy 2");
                if (shell.Panes.Notice?.Contains("a diff has the full page", StringComparison.Ordinal) != true)
                {
                    found.Add($"under a full-page diff: {shell.Panes.Notice ?? "not a word"}");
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

    private static bool IsIn<TView>(Window window) where TView : Visual =>
        (window.FocusManager?.GetFocusedElement() as Visual)?.GetSelfAndVisualAncestors().OfType<TView>().Any() == true;

    [Test]
    public async Task A_project_without_the_page_is_greyed_says_why_and_its_key_leaves_the_page()
    {
        const string why = "Billing Engine has no Deployments page: it needs a profile with a deployments section.";
        var found = await HeadlessApp.RunAsync(async () =>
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
                var pill = Pills(Row(window)!)[1];
                var peer = ControlAutomationPeer.CreatePeerForElement(pill);
                var greyed = (pill.IsEffectivelyEnabled, ToolTip.GetShowOnDisabled(pill), ToolTip.GetTip(pill) as string, peer.GetName());
                Keys.Press(window, Key.D3, RawInputModifiers.Alt);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                return (greyed, After: $"{shell.CurrentPageKey} of {CopiedProjects.MarkedIn(shell)}: {shell.Panes.Notice}");
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(found.greyed).IsEqualTo((false, true, why, why));
        await Assert.That(found.After).IsEqualTo($"deployments of Sample Project: {why}");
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
