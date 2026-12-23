using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Features.WorkItems;

/// <summary>
/// Every link and mention in the work item pane's texts, clicked in a real (headless) <see cref="WorkItemDetailView"/>:
/// the description, the acceptance criteria and a comment. Each command the pane hands to <see cref="MarkdownView"/>
/// takes the parameter the view passes (before: the link command took a string, the view passes a
/// <see cref="Uri"/>). Fixture work item 4110 (its HTML texts, and an automation comment linking Task 4150's page).
/// </summary>
public class WorkItemPaneLinkTests
{
    private const string TaskPage = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150";

    [Test]
    public async Task A_click_on_a_link_in_every_text_opens_it_and_nothing_throws()
    {
        var (browser, beside) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var opener = new Opener();
            using var tab = new WorkItemItemTab(4110, fixtures.Connection, test.Services, opener);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var (window, view) = Show(tab.Detail);

            // Overview: the description and the acceptance criteria; then Discussion: the comments.
            foreach (var link in Links(view))
            {
                link.GetProvider<IInvokeProvider>()!.Invoke();
            }

            tab.Detail.SelectedTab = WorkItemTab.Discussion;
            Layouts.Settle(window, rounds: 2);
            foreach (var link in Links(view))
            {
                link.GetProvider<IInvokeProvider>()!.Invoke();
            }

            await test.Services.Actions.LastRun;
            Dispatcher.UIThread.RunJobs();
            window.Close();
            return (test.Launcher.Opened.Select(u => u.AbsoluteUri).ToList(), opener.Opened.ToList());
        });

        // The description's and the criteria's web links go to the browser; the comment's link to a work item page of the
        // connected organisation and project opens that item beside.
        await Assert.That(browser).Contains("https://wiki.example.test/support/order-search");
        await Assert.That(browser).Contains("https://wiki.example.test/support/search-timing");
        await Assert.That(browser).DoesNotContain(TaskPage);
        await Assert.That(beside).IsEquivalentTo([new ItemRef("workitem", "4150")]);
    }

    [Test]
    public async Task A_ctrl_click_on_a_link_opens_the_browser()
    {
        var (browser, beside) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var opener = new Opener();
            using var tab = new WorkItemItemTab(4110, fixtures.Connection, test.Services, opener);
            tab.OnShown();
            await tab.WhenIdleAsync();
            tab.Detail.SelectedTab = WorkItemTab.Discussion;
            var (window, view) = Show(tab.Detail);
            var comment = view.GetVisualDescendants().OfType<MarkdownView>().First(m => m.IsEffectivelyVisible && m.Markdown!.Contains("Task 4150", StringComparison.Ordinal));
            var link = Links(comment).Single();

            // The browser gesture is the modifiers of the pointer that clicks: pressed with Ctrl on the text, then the link.
            var centre = comment.TranslatePoint(new Point(4, 4), window)!.Value;
            window.MouseDown(centre, MouseButton.Left, RawInputModifiers.Control);
            link.GetProvider<IInvokeProvider>()!.Invoke();
            window.MouseUp(centre, MouseButton.Left, RawInputModifiers.Control);

            Dispatcher.UIThread.RunJobs();
            window.Close();
            return (test.Launcher.Opened.Select(u => u.AbsoluteUri).ToList(), opener.Opened.ToList());
        });

        await Assert.That(browser).IsEquivalentTo([TaskPage]);
        await Assert.That(beside).IsEmpty();
    }

    [Test]
    public async Task A_mention_chip_opens_beside_and_in_the_browser_on_ctrl_click()
    {
        var (browser, beside) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var opener = new Opener();
            using var tab = new WorkItemItemTab(4110, fixtures.Connection, test.Services, opener);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var (window, view) = Show(tab.Detail);
            var chip = view.GetVisualDescendants().OfType<MentionChip>().First(c => c.IsEffectivelyVisible && c.Mention?.Id == 4112);

            Click(window, chip, RawInputModifiers.None);
            Click(window, chip, RawInputModifiers.Control);
            await test.Services.Actions.LastRun;
            Dispatcher.UIThread.RunJobs();
            window.Close();
            return (test.Launcher.Opened.Select(u => u.AbsoluteUri).ToList(), opener.Opened.ToList());
        });

        await Assert.That(beside).IsEquivalentTo([new ItemRef("workitem", "4112")]);
        await Assert.That(browser.Single()).EndsWith("/_workitems/edit/4112");
    }

    private static (Window Window, WorkItemDetailView View) Show(WorkItemDetailViewModel detail)
    {
        var view = new WorkItemDetailView { DataContext = detail };
        var window = new Window { Width = 900, Height = 4000, Content = view };
        window.Show();
        Layouts.Settle(window, rounds: 2);
        return (window, view);
    }

    private static void Click(Window window, Control target, RawInputModifiers modifiers)
    {
        var centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, modifiers);
        window.MouseUp(centre, MouseButton.Left, modifiers);
    }

    // The hyperlinks of every visible Markdown view under root.
    private static List<AutomationPeer> Links(Control root)
    {
        var found = new List<AutomationPeer>();
        foreach (var viewer in root.GetVisualDescendants().OfType<MarkdownViewer>().Where(v => v.IsEffectivelyVisible))
        {
            Collect(ControlAutomationPeer.CreatePeerForElement(viewer));
        }

        return found;

        void Collect(AutomationPeer peer)
        {
            foreach (var child in peer.GetChildren())
            {
                if (child.GetAutomationControlType() == AutomationControlType.Hyperlink && child.GetProvider<IInvokeProvider>() is not null)
                {
                    found.Add(child);
                }

                Collect(child);
            }
        }
    }

    private sealed class Opener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }
}
