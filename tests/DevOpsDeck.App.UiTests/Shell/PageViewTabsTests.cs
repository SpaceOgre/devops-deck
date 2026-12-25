using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// A page's views as tabs in the toolbar's title place (<c>PageToolbar.Views</c>): their layout down to the narrowest
/// list, what a screen reader hears, a click and Ctrl+1 to Ctrl+3 in the real window.
/// </summary>
public class PageViewTabsTests
{
    [Test]
    public async Task The_tabs_keep_their_width_and_the_status_goes_before_refresh_becomes_its_icon()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            PageViews views = null!;
            views = new PageViews(new PaneFocus(), i => views.Select(i), "Sprints", "Backlog", "Plan");
            views.Select(0);
            views.Tabs[2].Badge = "4 not sent";
            var toolbar = new PageToolbar { Title = "Sprints", Views = views, Status = "Updated 09:41" };
            var plain = new PageToolbar { Title = "Sprints", Status = "Updated 09:41" };
            var host = new Border { Child = toolbar, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var plainHost = new Border { Child = plain, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = new Window { Width = 1000, Height = 200, Content = new StackPanel { Children = { host, plainHost } } };
            window.Show();
            try
            {
                var widest = (int)LayoutWidths.Token("Size.ListPane") + 100;
                var narrowest = (int)LayoutWidths.Token("Size.ListPane.Min");
                List<double>? natural = null;
                var statusGone = false;
                var iconOnly = false;
                foreach (var width in LayoutWidths.Sweep(widest, narrowest))
                {
                    host.Width = plainHost.Width = width;
                    await Layouts.SettleAsync(window);
                    var at = $"{width}";
                    var tabs = toolbar.GetVisualDescendants().OfType<TabBarItem>().ToList();
                    var panel = toolbar.GetVisualDescendants().OfType<ToolbarViewsPanel>().Single();
                    var status = panel.Children[1];
                    var refresh = (Button)panel.Children[2];
                    var fit = (FitSwitch)refresh.Content!;
                    var boxes = tabs.Select(t => Boxes.OrEmpty(t, toolbar)).ToList();
                    natural ??= [.. boxes.Select(b => b.Width)];

                    if (toolbar.Bounds.Height != LayoutWidths.Token("Size.Toolbar") || plain.Bounds.Height != toolbar.Bounds.Height)
                    {
                        found.Add($"{at}: the toolbar is {toolbar.Bounds.Height} px high, the plain one {plain.Bounds.Height}");
                    }

                    if (tabs.Count != 3 || boxes.Any(b => b.Width < 1) || !boxes.Select(b => b.Width).SequenceEqual(natural))
                    {
                        found.Add($"{at}: the tabs are {string.Join(", ", boxes.Select(b => b.Width))} px wide, not {string.Join(", ", natural)}");
                    }

                    // The first tab's name stands where the title does, and the bar under it on the toolbar's rule.
                    var title = plain.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Sprints" && t.IsEffectivelyVisible);
                    var first = tabs[0].GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_Title");
                    if (Math.Abs(Boxes.OrEmpty(first, toolbar).X - Boxes.OrEmpty(title, plain).X) > 0.5)
                    {
                        found.Add($"{at}: the first tab's name is at x {Boxes.OrEmpty(first, toolbar).X}, the title at {Boxes.OrEmpty(title, plain).X}");
                    }

                    if (Math.Abs(boxes[0].Bottom - (toolbar.Bounds.Height - 1)) > 0.5)
                    {
                        found.Add($"{at}: the tabs end at y {boxes[0].Bottom}, not on the rule");
                    }

                    var refreshBox = Boxes.OrEmpty(refresh, toolbar);
                    var statusShown = status.Bounds.Width > 0.5;
                    if (refreshBox.Right > toolbar.Bounds.Width - 11.5 || refreshBox.X < boxes[2].Right - 0.5)
                    {
                        found.Add($"{at}: Refresh ({refreshBox}) is not between the tabs ({boxes[2]}) and the edge");
                    }

                    if (statusShown && (Boxes.OrEmpty(status, toolbar).X < boxes[2].Right - 0.5 || Boxes.OrEmpty(status, toolbar).Right > refreshBox.X + 0.5))
                    {
                        found.Add($"{at}: the status lies over something");
                    }

                    if ((statusGone && statusShown) || (iconOnly && !fit.ShowsCompact))
                    {
                        found.Add($"{at}: a part came back as the pane got narrower");
                    }

                    if (fit.ShowsCompact && statusShown)
                    {
                        found.Add($"{at}: Refresh is its icon while the status still shows");
                    }

                    statusGone = !statusShown;
                    iconOnly = fit.ShowsCompact;
                    if (ToolTip.GetTip(refresh) as string != "Refresh (F5)" || AutomationProperties.GetName(refresh) != "Refresh")
                    {
                        found.Add($"{at}: Refresh lost its tooltip or name");
                    }
                }

                if (!statusGone || !iconOnly)
                {
                    found.Add($"at {narrowest} px the status shows: {!statusGone}, Refresh is its icon: {iconOnly}");
                }

                host.Width = widest;
                await Layouts.SettleAsync(window);
                var wide = toolbar.GetVisualDescendants().OfType<ToolbarViewsPanel>().Single();
                if (wide.Children[1].Bounds.Width < 1 || ((FitSwitch)((Button)wide.Children[2]).Content!).ShowsCompact)
                {
                    found.Add("widened again, the status or the word Refresh did not come back");
                }

                if (plain.GetVisualDescendants().OfType<TabBarItem>().Any())
                {
                    found.Add("a toolbar without views has tabs");
                }
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_screen_reader_hears_the_page_its_tabs_and_the_selected_one()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            shell.NavigateTo(PipelinesFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var bar = Toolbar(window).GetVisualDescendants().OfType<TabBar>().Single();
            var barPeer = ControlAutomationPeer.CreatePeerForElement(bar);
            if (barPeer.GetAutomationControlType() != AutomationControlType.Tab || barPeer.GetName() != "Pipelines")
            {
                found.Add($"the tab list is a {barPeer.GetAutomationControlType()} named '{barPeer.GetName()}'");
            }

            var page = (PipelinesViewModel)shell.CurrentPage!;
            page.Views.Tabs[1].Badge = "4 not sent";
            await Layouts.SettleAsync(window);
            var heard = Tabs(window)
                .Select(t => ControlAutomationPeer.CreatePeerForElement(t))
                .Select(p => (Type: p.GetAutomationControlType(), Name: p.GetName(), p.GetProvider<ISelectionItemProvider>()?.IsSelected))
                .ToList();
            if (!heard.SequenceEqual([(AutomationControlType.TabItem, "Runs", true), (AutomationControlType.TabItem, "Pipelines, 4 not sent", false), (AutomationControlType.TabItem, "Library", false)]))
            {
                found.Add("the tabs are " + string.Join("; ", heard));
            }

            var tips = Tabs(window).Select(t => ToolTip.GetTip(t) as string).ToList();
            if (!tips.SequenceEqual(["Runs (Ctrl+1)", "Pipelines: 4 not sent (Ctrl+2)", "Library (Ctrl+3)"]))
            {
                found.Add("the tooltips are " + string.Join("; ", tips));
            }

            // Selecting through the accessibility tree switches the view.
            ControlAutomationPeer.CreatePeerForElement(Tabs(window)[1]).GetProvider<ISelectionItemProvider>()!.Select();
            await Layouts.SettleAsync(window);
            if (!page.IsPipelinesView || barPeer.GetProvider<ISelectionProvider>()?.GetSelection().Single().GetName() != "Pipelines, 4 not sent")
            {
                found.Add("Select on the Pipelines tab did not show the view");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_click_on_a_tab_switches_the_view_and_the_list_keys_work_at_once()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            shell.NavigateTo(PipelinesFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var page = (PipelinesViewModel)shell.CurrentPage!;

            // The first showing of the Pipelines view has no rows yet: the list's frame holds the keyboard until they arrive.
            var firstVisit = true;
            foreach (var (tab, pipelines) in new[] { (1, true), (0, false), (0, false), (1, true) })
            {
                var item = Tabs(window)[tab];
                var centre = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
                window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(centre, MouseButton.Left, RawInputModifiers.None);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var at = $"after a click on tab {tab}";
                if (page.IsPipelinesView != pipelines || !Tabs(window)[tab].IsSelected)
                {
                    found.Add($"{at}: the Pipelines view shows: {page.IsPipelinesView}");
                }

                if (!OnRowOrEmptyList(window, firstVisit) || shell.Panes.Focused != Pane.List)
                {
                    found.Add($"{at}: the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}, pane {shell.Panes.Focused}");
                }

                var first = page.SubjectName;
                Keys.Press(window, Key.J, RawInputModifiers.None);
                var second = page.SubjectName;
                Keys.Press(window, Key.K, RawInputModifiers.None);
                if (second == first || page.SubjectName != first)
                {
                    found.Add($"{at}: j and k went {first} → {second} → {page.SubjectName}");
                }

                firstVisit = false;
            }

            if (test.Services.Settings.Current.PipelineRunOptions.View != PipelinesPageView.Pipelines)
            {
                found.Add("the view shown last was not saved");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Ctrl_and_a_digit_choose_the_view_from_every_pane_and_a_text_box()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            shell.NavigateTo(PipelinesFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var page = (PipelinesViewModel)shell.CurrentPage!;
            var view = window.GetVisualDescendants().OfType<PipelinesView>().Single();

            await Switch("from the list, the first showing", Key.D2, pipelines: true, firstVisit: true);
            await Switch("from the list", Key.D1, pipelines: false);

            shell.Panes.Focus(Pane.Detail);
            await Switch("from the detail pane", Key.D2, pipelines: true);
            shell.Panes.Focus(Pane.Detail);
            await Switch("from the pipeline's pane", Key.D1, pipelines: false);

            var runsFilter = view.FindControl<TextBox>("SearchBox")!;
            runsFilter.Focus();
            await Layouts.SettleAsync(window);
            await Switch("from the runs' filter box", Key.D2, pipelines: true);
            var pipelinesFilter = view.FindControl<TextBox>("PipelineSearchBox")!;
            pipelinesFilter.Focus();
            await Layouts.SettleAsync(window);
            await Switch("from the pipelines' filter box", Key.D1, pipelines: false);

            if (!shell.StartAction("open-beside:workitem:4150"))
            {
                found.Add("nothing opened beside");
            }

            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (shell.Panes.Focused != Pane.Side)
            {
                found.Add($"the side pane does not have the focus: {shell.Panes.Focused}");
            }

            await Switch("from the side pane", Key.D2, pipelines: true);
            await Switch("back", Key.D1, pipelines: false);

            // A number past the last view does nothing.
            await Switch("Ctrl+3 with two views", Key.D3, pipelines: false, focusesList: false);

            // With the list hidden the keys still switch, and the detail pane keeps the focus.
            Keys.Press(window, Key.B, RawInputModifiers.Control);
            Keys.Press(window, Key.D2, RawInputModifiers.Control);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (!page.IsPipelinesView || shell.Panes.Focused != Pane.Detail)
            {
                found.Add($"with the list hidden: Pipelines {page.IsPipelinesView}, focus on {shell.Panes.Focused}");
            }

            async Task Switch(string at, Key key, bool pipelines, bool focusesList = true, bool firstVisit = false)
            {
                Keys.Press(window, key, RawInputModifiers.Control);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                if (page.IsPipelinesView != pipelines)
                {
                    found.Add($"{at}: the Pipelines view shows: {page.IsPipelinesView}");
                }

                if (focusesList && (shell.Panes.Focused != Pane.List || !OnRowOrEmptyList(window, firstVisit)))
                {
                    found.Add($"{at}: the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}, pane {shell.Panes.Focused}");
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Ctrl_and_a_digit_wait_for_the_palette_and_a_dialog_and_pages_without_views_keep_them()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            shell.NavigateTo(PipelinesFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var page = (PipelinesViewModel)shell.CurrentPage!;

            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            Keys.Press(window, Key.D2, RawInputModifiers.Control);
            if (!shell.Palette.IsOpen || page.IsPipelinesView)
            {
                found.Add($"with the palette open: open {shell.Palette.IsOpen}, Pipelines {page.IsPipelinesView}");
            }

            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            shell.StartAction("select-run:9141");
            await shell.WhenIdleAsync();
            page.Panel.Detail.StartAction(PipelineActions.Cancel.Name);
            await test.Services.Actions.WhenConfirmingAsync();
            await Layouts.SettleAsync(window);
            Keys.Press(window, Key.D2, RawInputModifiers.Control);
            if (page.IsPipelinesView)
            {
                found.Add("Ctrl+2 switched the view under a dialog");
            }

            test.Services.Actions.Cancel();
            await Layouts.SettleAsync(window);

            shell.NavigateTo(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var list = (IPanePage)shell.CurrentPage!;
            var subject = list.SubjectName;
            foreach (var key in new[] { Key.D1, Key.D2, Key.D3 })
            {
                Keys.Press(window, key, RawInputModifiers.Control);
            }

            if (list.Views is not null || !ReferenceEquals(shell.CurrentPage, list) || list.SubjectName != subject || list.Panes.Focused != Pane.List || list.Panes.Notice is not null)
            {
                found.Add($"Ctrl+digit did something on a page without views: {list.SubjectName}, {list.Panes.Notice}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Enter_and_space_on_a_page_tab_choose_its_view_with_a_ring_and_a_held_key_acts_once()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            shell.NavigateTo(PipelinesFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var page = (PipelinesViewModel)shell.CurrentPage!;

            await OnTab("Enter on the Pipelines tab", 1, Key.Enter, pipelines: true);
            await OnTab("Space on the Runs tab", 0, Key.Space, pipelines: false);
            if (window.FocusManager?.GetFocusedElement() is not ListBoxItem row || !row.Classes.Contains(":focus-visible"))
            {
                found.Add("a tab chosen with the keyboard leaves no focus ring on the row");
            }

            var runs = Tabs(window)[0];
            var centre = runs.TranslatePoint(new Point(runs.Bounds.Width / 2, runs.Bounds.Height / 2), window)!.Value;
            window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(centre, MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (window.FocusManager?.GetFocusedElement() is not ListBoxItem clicked || clicked.Classes.Contains(":focus-visible"))
            {
                found.Add("a clicked tab leaves a focus ring on the row");
            }

            // Held: the second key-down without a key-up does not choose (and move the focus) again.
            window.KeyPress(Key.D1, RawInputModifiers.Control, PhysicalKey.Digit1, null);
            await Layouts.SettleAsync(window);
            shell.Panes.Focus(Pane.Detail);
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.D1, RawInputModifiers.Control, PhysicalKey.Digit1, null);
            await Layouts.SettleAsync(window);
            if (shell.Panes.Focused != Pane.Detail)
            {
                found.Add($"a held Ctrl+1 moved the focus again: {shell.Panes.Focused}");
            }

            window.KeyRelease(Key.D1, RawInputModifiers.Control, PhysicalKey.Digit1, null);

            async Task OnTab(string at, int tab, Key key, bool pipelines)
            {
                Tabs(window)[tab].Focus(NavigationMethod.Tab);
                await Layouts.SettleAsync(window);
                Keys.Press(window, key, RawInputModifiers.None);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                if (page.IsPipelinesView != pipelines || shell.Panes.Focused != Pane.List)
                {
                    found.Add($"{at}: the Pipelines view shows: {page.IsPipelinesView}, focus on {shell.Panes.Focused}");
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Enter_on_a_panes_tab_shows_it_and_on_the_shown_one_stays_the_panes()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            shell.NavigateTo(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var page = (IPanePage)shell.CurrentPage!;
            var detail = (PullRequestDetailViewModel)page.SubjectContent!;

            TabBarItem Tab(string title) => window.GetVisualDescendants().OfType<TabBarItem>()
                .Single(t => t.IsEffectivelyVisible && t.Title == title);

            async Task Press(Key key)
            {
                Keys.Press(window, key, RawInputModifiers.None);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            Tab("Files").Focus(NavigationMethod.Tab);
            await Layouts.SettleAsync(window);
            await Press(Key.Enter);
            if (!Tab("Files").IsSelected || shell.Panes.Focused != Pane.Detail)
            {
                found.Add($"Enter on the Files tab: shown {Tab("Files").IsSelected}, focus on {shell.Panes.Focused}");
            }

            // The tab keeps the focus (as after a click): j and Enter still go to the files under it.
            // The first rows are folders, which Enter folds and unfolds.
            for (var i = 0; i < 6 && !detail.IsDiffOpen; i++)
            {
                await Press(Key.J);
                await Press(Key.Enter);
            }

            if (!detail.IsDiffOpen)
            {
                found.Add("Enter with the focus on the shown tab did not open the file's diff");
            }

            await Press(Key.Escape);
            var comments = Tab("Comments");
            var peer = ControlAutomationPeer.CreatePeerForElement(comments);
            var expected = $"Comments, {comments.CountDescription}";
            if (string.IsNullOrEmpty(comments.CountDescription) || peer.GetName() != expected)
            {
                found.Add($"the Comments tab is heard as '{peer.GetName()}', not '{expected}'");
            }

            AutomationProperties.SetName(comments, "Discussion");
            if (peer.GetName() != "Discussion")
            {
                found.Add($"a name the view gives does not win: '{peer.GetName()}'");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static bool OnRowOrEmptyList(MainWindow window, bool mayBeEmpty) =>
        window.FocusManager?.GetFocusedElement() is ListBoxItem { IsSelected: true }
        || (mayBeEmpty && window.FocusManager?.GetFocusedElement() is PaneFrame { Name: "ListFrame" });

    private static PageToolbar Toolbar(MainWindow window) =>
        window.GetVisualDescendants().OfType<PipelinesView>().Single()
            .GetVisualDescendants().OfType<PageToolbar>().Single(t => t.IsEffectivelyVisible);

    private static List<TabBarItem> Tabs(MainWindow window) => [.. Toolbar(window).GetVisualDescendants().OfType<TabBarItem>()];
}
