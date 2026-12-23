using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// A check on the Overview, clicked in a headless window as a mouse would: a click opens its run beside, a Ctrl+click its
/// results page in the browser (through the action pipeline), another host's page only in the browser, and a check that
/// links nowhere is plain text with no button.
/// </summary>
public class CheckClickTests
{
    [Test]
    public async Task A_click_opens_a_check_s_run_beside_and_ctrl_click_its_page_in_the_browser()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var opener = new Opener();
            using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services, opener);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var detail = (PullRequestDetailViewModel)tab.Content;
            var view = new PullRequestDetailView { DataContext = detail };
            var window = new Window { Width = 1000, Height = 1400, Content = view };
            window.Show();
            Layouts.Settle(window);

            var buttons = view.GetVisualDescendants().OfType<LinkButton>()
                .Where(b => b.IsEffectivelyVisible && b.DataContext is CheckEntry)
                .ToDictionary(b => AutomationProperties.GetName(b)!);
            var run = buttons["orders-api CI"];
            var gate = buttons["sonar/quality-gate"];

            Click(window, run, RawInputModifiers.None);
            Click(window, run, RawInputModifiers.Control);
            await test.Services.Actions.LastRun;
            var afterRun = test.Launcher.Opened.Select(u => u.AbsoluteUri).ToList();
            Click(window, gate, RawInputModifiers.None);
            await test.Services.Actions.LastRun;
            var plainChecks = detail.Checks.Entries.Count(c => !c.IsLink);
            var result = (
                Beside: string.Join(",", opener.Opened),
                RunBrowser: string.Join(",", afterRun),
                GateBrowser: test.Launcher.Opened.Last().AbsoluteUri,
                Buttons: buttons.Count,
                Plain: plainChecks);
            window.Close();
            return result;
        });

        await Assert.That(seen.Beside).IsEqualTo($"{PipelinesFeature.RunItemKind}:9120");
        await Assert.That(seen.RunBrowser).IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120");
        await Assert.That(seen.GateBrowser).IsEqualTo("https://quality.example.com/dashboard?id=orders-api&pullRequest=4821");
        await Assert.That(seen.Buttons).IsEqualTo(2);
        await Assert.That(seen.Plain).IsGreaterThan(0);
    }

    private static void Click(Window window, Control target, RawInputModifiers modifiers)
    {
        target.BringIntoView();
        Layouts.Settle(window);
        var centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, modifiers);
        window.MouseUp(centre, MouseButton.Left, modifiers);
        Layouts.Settle(window);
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
