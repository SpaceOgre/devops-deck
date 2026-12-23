using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>A long message in <see cref="ErrorBanner"/> wraps inside the banner, however narrow it is.</summary>
public class ErrorBannerTests
{
    [Test]
    public async Task A_long_message_wraps_inside_the_banner()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            var banner = new ErrorBanner
            {
                // One sentence, then a name with no space in it, as a repository or pipeline name can be.
                Text = "Could not load the pull requests: Azure DevOps did not answer (offline?); the list shows what was loaded at 09:41. "
                    + "The request for sample-service-with-a-very-long-name_that_has_no_place_to_break_in_it_at_all_whatsoever failed.",
            };
            var host = new Border { Child = banner, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = new Window { Width = 1000, Height = 400, Content = host };
            window.Show();
            try
            {
                foreach (var width in LayoutWidths.Sweep(900, (int)LayoutWidths.Token("Size.ListPane.Min")))
                {
                    host.Width = width;
                    await Layouts.SettleAsync(window);
                    var text = banner.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == banner.Text);
                    var right = text.TranslatePoint(new Point(text.Bounds.Width, 0), banner)!.Value.X;
                    if (right > banner.Bounds.Width + 0.5 || text.TextLayout.TextLines.Sum(l => l.Width > text.Bounds.Width + 0.5 ? 1 : 0) > 0)
                    {
                        found.Add($"at {width}: the text ends at {right} of {banner.Bounds.Width} px");
                    }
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
}
