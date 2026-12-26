using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>What a <see cref="MarkdownView"/> draws of a coloured <c>span</c> and of a <c>br</c> in a table.</summary>
public class LineBreaksAndSpansViewTests
{
    private const string Text = """
        <p>Words <span style="color:yellow">yellow</span> and <span style="color:navy">navy</span></p>

        | h | i |
        |---|---|
        | a<br>b | <span style="color:navy">c</span> |
        """;

    [Test]
    public async Task A_colour_can_be_read_and_follows_a_change_of_theme()
    {
        var (dark, light, copied) = await HeadlessApp.RunAsync(async () =>
        {
            var app = Application.Current!;
            var original = app.RequestedThemeVariant;
            app.RequestedThemeVariant = ThemeVariant.Dark;
            var view = new MarkdownView { Markdown = Text };
            var window = new Window { Width = 800, Height = 600, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();

            var inDark = Colours(view);
            app.RequestedThemeVariant = ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs();
            var inLight = Colours(view);

            var viewer = view.GetVisualDescendants().OfType<MarkdownViewer>().Single();
            viewer.SelectAll();
            var selected = viewer.SelectedText;
            app.RequestedThemeVariant = original;
            window.Close();
            return (inDark, inLight, selected);
        });

        foreach (var (theme, colours) in new[] { (ThemeVariant.Dark, dark), (ThemeVariant.Light, light) })
        {
            await Assert.That(colours.Count).IsEqualTo(3);
            var surfaces = await HeadlessApp.RunAsync(() => Task.FromResult(Surfaces(theme)));
            await Assert.That(colours.Values.All(c => surfaces.All(s => Contrast.Ratio((c.R, c.G, c.B), s) >= Contrast.MinimumText))).IsTrue();
        }

        // Yellow needs no change on dark and navy none on light: each theme moved the one it could not read.
        await Assert.That(dark["yellow"]).IsEqualTo(Colors.Yellow);
        await Assert.That(light["yellow"]).IsNotEqualTo(Colors.Yellow);
        await Assert.That(light["navy"]).IsEqualTo(Colors.Navy);
        await Assert.That(dark["navy"]).IsNotEqualTo(Colors.Navy);
        await Assert.That(copied).Contains("Words yellow and navy");
        await Assert.That(copied).DoesNotContain("<");
    }

    // The colour of each span, by its words.
    private static Dictionary<string, Color> Colours(MarkdownView view) => view.GetVisualDescendants().OfType<TextBlock>()
        .SelectMany(t => Spans(t.Inlines ?? []))
        .ToDictionary(s => string.Concat(s.Inlines.OfType<Run>().Select(r => r.Text)), s => ((ISolidColorBrush)s.Foreground!).Color);

    private static IEnumerable<Span> Spans(IEnumerable<Inline> inlines) =>
        inlines.OfType<Span>().SelectMany(s => Spans(s.Inlines).Prepend(s)).Where(s => s.IsSet(TextElement.ForegroundProperty));

    private static List<(byte, byte, byte)> Surfaces(ThemeVariant theme) => [.. Contrast.TextSurfaces.Select(key =>
    {
        Application.Current!.TryGetResource(key, theme, out var value);
        var c = ((ISolidColorBrush)value!).Color;
        return (c.R, c.G, c.B);
    })];
}
