using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// A help topic beside Settings › Team profile in the real (headless) window with the default fixtures, at the widths the
/// layout rules name from 1600 to 900 px: beside the page while the page area holds it (the list-less threshold), over
/// the page as the stage below it; the topic's text and its picture stay inside the side pane (no sideways scroll), and
/// the page's "?" buttons stay inside the page.
/// </summary>
public class HelpBesideLayoutTests
{
    [Test]
    public async Task A_topic_fits_beside_settings_from_1600_to_900()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, 1600);
            window.Show();
            try
            {
                shell.Start(MainWindowViewModel.SettingsPage);
                await shell.WhenIdleAsync();
                ((SettingsViewModel)shell.CurrentPage!).StartAction("tab:profile");
                var tab = shell.OpenBeside(new ItemRef(HelpFeature.ItemKind, HelpTopics.DeployTargetsId));
                if (tab is null)
                {
                    return ["the topic did not open"];
                }

                await tab.Loaded;
                await Settle(window);
                await UntilPictureDrawnAsync(window);
                var wideFrom = (int)Math.Round(LayoutWidths.Limits().WideWithoutListFrom + LayoutWidths.Token("Size.Rail"));
                foreach (var width in LayoutWidths.NamedOnly(1600, 900).Union([wideFrom + 1, wideFrom - 1]).OrderDescending())
                {
                    window.Width = width;
                    await Settle(window);
                    Check(window, width, width >= wideFrom ? PaneMode.Wide : PaneMode.Narrow, found);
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

    private static void Check(MainWindow window, int width, PaneMode expected, List<string> found)
    {
        var at = $"at {width} px";
        if (window.SideLayout.Mode != expected)
        {
            found.Add($"{at}: {window.SideLayout.Mode}, expected {expected}");
            return;
        }

        var side = window.FindControl<Control>("Side");
        var page = window.GetVisualDescendants().OfType<SettingsView>().FirstOrDefault();
        var topic = window.GetVisualDescendants().OfType<HelpTopicView>().FirstOrDefault(v => v.IsEffectivelyVisible);
        if (side is null || page is null || topic is null)
        {
            found.Add($"{at}: no side pane, Settings page or topic shown");
            return;
        }

        var sideBox = Boxes.OrEmpty(side, window);
        var pageBox = Boxes.OrEmpty(page, window);
        if (expected == PaneMode.Wide && sideBox.X < pageBox.Right - 1)
        {
            found.Add($"{at}: the side pane {sideBox} lies over the page {pageBox}");
        }

        // Nothing of the topic scrolls sideways or leaves the side pane: its text, its code blocks, its picture.
        foreach (var scroller in topic.GetVisualDescendants().OfType<ScrollViewer>())
        {
            if (scroller.Extent.Width > scroller.Viewport.Width + 1 && scroller.HorizontalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
                && !IsCodeBlock(scroller))
            {
                found.Add($"{at}: the topic scrolls sideways ({scroller.Extent.Width} in {scroller.Viewport.Width})");
            }
        }

        foreach (var image in topic.GetVisualDescendants().OfType<Image>().Where(i => i.Source is not null && i.IsEffectivelyVisible))
        {
            var box = Boxes.OrEmpty(image, window);
            if (box.X < sideBox.X - 0.5 || box.Right > sideBox.Right + 0.5)
            {
                found.Add($"{at}: a picture {box} leaves the side pane {sideBox}");
            }
        }

        if (!topic.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null))
        {
            found.Add($"{at}: the topic's picture is not drawn");
        }

        // The page's "?" buttons, while the page is shown (wide), lie inside it.
        if (expected == PaneMode.Wide)
        {
            var helpButtons = page.GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(HelpFeature.CommandPrefix, StringComparison.Ordinal) == true)
                .ToList();
            if (helpButtons.Count == 0)
            {
                found.Add($"{at}: no \"?\" button on Settings › Team profile");
            }

            foreach (var button in helpButtons)
            {
                var box = Boxes.OrEmpty(button, window);
                if (box.X < pageBox.X - 0.5 || box.Right > pageBox.Right + 0.5)
                {
                    found.Add($"{at}: a \"?\" button {box} leaves the page {pageBox}");
                }
            }
        }
    }

    // A code block may scroll sideways on its own (a long JSON line), as it does in a description.
    private static bool IsCodeBlock(ScrollViewer scroller) =>
        scroller.GetVisualAncestors().OfType<Control>().Any(c => c.GetType().Name.Contains("Code", StringComparison.Ordinal));

    // The topic's picture is read off the UI thread and drawn on a later layout pass: wait for it once.
    private static Task UntilPictureDrawnAsync(Window window) => Layouts.UntilAsync(
        window,
        () => window.GetVisualDescendants().OfType<HelpTopicView>().Any(v => v.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null)),
        "the topic's picture drawn");

    private static async Task Settle(Window window)
    {
        for (var i = 0; i < 4; i++)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            await MarkdownImageLoads.WhenIdleAsync();
            await Task.Yield();
        }
    }
}
