using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.UiTests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.UiTests.Shell;

public class SlowdownWindowTests
{
    private static readonly string[] _pages = [MainWindowViewModel.HomePage, PullRequestsFeature.PageKey, "pipelines", "deployments", "wiki", "settings"];

    [Test]
    [Arguments(900)]
    [Arguments(1440)]
    public async Task The_footer_says_it_on_every_page_without_moving_anything_or_taking_the_focus(int width)
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var checkedPages = 0;
                foreach (var page in _pages)
                {
                    shell.NavigateTo(page);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    var before = Footer(window)?.Bounds.Height;
                    var focus = window.FocusManager?.GetFocusedElement();

                    test.Services.Slowdown.Record(
                        new AdoRateLimitStatus(null, null, null, null, null, test.Time.GetUtcNow(), TimeSpan.FromSeconds(2)), HttpStatusCode.OK);
                    await Layouts.SettleAsync(window);

                    var footer = Footer(window);
                    var line = footer?.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "PART_Slowdown");
                    if (footer is null || line is null || !line.IsEffectivelyVisible || line.Bounds.Width <= 0)
                    {
                        found.Add($"{width} px, {page}: not said");
                        continue;
                    }

                    var right = line.TranslatePoint(new Point(line.Bounds.Width, 0), footer)!.Value.X;
                    if (right > footer.Bounds.Width)
                    {
                        found.Add($"{width} px, {page}: out of the footer");
                    }

                    // Settings without anything beside has no footer until there is something to say.
                    if (before is > 0 && Math.Abs(footer.Bounds.Height - before.Value) > 0.5)
                    {
                        found.Add($"{width} px, {page}: the footer went from {before} to {footer.Bounds.Height} high");
                    }

                    if (!ReferenceEquals(focus, window.FocusManager?.GetFocusedElement()))
                    {
                        found.Add($"{width} px, {page}: the focus moved");
                    }

                    test.Time.Advance(TimeSpan.FromMinutes(5));
                    await Layouts.SettleAsync(window);
                    if (line.IsEffectivelyVisible)
                    {
                        found.Add($"{width} px, {page}: still said after five minutes");
                    }

                    checkedPages++;
                }

                if (checkedPages != _pages.Length)
                {
                    found.Add($"{width} px: {checkedPages} of {_pages.Length} pages checked");
                }
            },
            width: width);

        await Assert.That(problems).IsEmpty();
    }

    private static PaneFooter? Footer(Window window) =>
        window.GetVisualDescendants().OfType<PaneFooter>().FirstOrDefault(f => f.IsEffectivelyVisible);
}
