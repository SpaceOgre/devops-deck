using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.MergeQueue;

/// <summary>
/// The page's texts that may be long, in a window: the queue's own sentence in the pane's attention box, which wraps, and the line that says the queue is not described, beside How and Hide.
/// </summary>
public class MergeQueuePageLayoutTests
{
    private const string Long = "Waiting at the platform until the inspection of the train ahead is over and the line to the coast is clear again";

    private static readonly int[] _widths = [1440, 1100, 900];

    [Test]
    public async Task A_long_sentence_wraps_in_the_attention_box_and_the_line_on_an_undescribed_queue_beside_its_buttons()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(profile: p => p with { MergeQueue = new MergeQueueSettings(SampleMergeQueue.Context, SampleMergeQueue.PriorityLabel) });
            fixtures.Capture.MapBody = (uri, body) => uri.Contains("/pullRequests/4842/statuses", StringComparison.OrdinalIgnoreCase)
                ? body.Replace("Car 1: inspection under way", Long, StringComparison.Ordinal)
                : body;
            using var test = fixtures.Services();
            using var page = new MergeQueueViewModel(fixtures.Connection, test.Services);
            var view = new MergeQueueView { DataContext = page };
            var window = new Window { Width = 1440, Height = 900, Content = view };
            window.Show();
            page.OnShown();
            await page.WhenLoadedAsync();
            page.StartAction("select-pull-request:4842");
            await page.WhenLoadedAsync();

            var found = new List<string>();
            foreach (var width in _widths)
            {
                window.Width = width;
                Layouts.Settle(window);
                var box = view.GetVisualDescendants().OfType<AttentionBox>().Single(b => b.IsEffectivelyVisible);
                var sentence = box.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text?.Contains(Long, StringComparison.Ordinal) == true);
                Check(sentence, [.. view.GetVisualDescendants().OfType<ActionRow>().Single().GetVisualDescendants().OfType<Button>()], $"the box at {width}");
                if (!Boxes.Of(box, window).Contains(Boxes.Of(sentence, window)) || (width == 900 && sentence.Bounds.Height < 2 * sentence.FontSize))
                {
                    found.Add($"the queue's sentence is cut or does not wrap at {width}");
                }

                var line = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == MergeQueueRules.NotDescribedText);
                Check(line, [.. ((Grid)line.Parent!).Children.OfType<Button>()], $"the line at {width}");
            }

            page.Panel.HideNotDescribed();
            Layouts.Settle(window);
            if (view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == MergeQueueRules.NotDescribedText && t.IsEffectivelyVisible))
            {
                found.Add("the line still shows after Hide");
            }

            window.Close();
            return found;

            void Check(Control text, IReadOnlyList<Control> buttons, string where)
            {
                var box = Boxes.Of(text, window);
                var shown = buttons.Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0).ToList();
                if (shown.Count == 0 || box.Width < 1 || text.DesiredSize.Height > text.Bounds.Height + 0.5)
                {
                    found.Add($"{where}: {shown.Count} buttons, text {box}");
                }

                found.AddRange(shown.Select(b => Boxes.Of(b, window)).Where(b => b.Intersects(box) || b.Right > window.Width)
                    .Select(b => $"{where}: button {b} over text {box} or outside"));
            }
        });

        await Assert.That(problems).IsEmpty();
    }
}
