using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.UiTests.Support;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// Code colours in a real (headless) <see cref="MarkdownView"/>: a block is shown plain, tokenised off the UI thread and
/// coloured from the <c>Syntax.*</c> tokens; the text, selection and copy stay the same; HTML in a block stays text; a
/// block over the cap or in another language stays plain; the colours follow the theme; and a view taken away is
/// collected.
/// </summary>
public class CodeColoursViewTests
{
    private const string Html = """
        Before

        ```html
        <div class="status"><script>alert('x')</script> <b>healthy</b></div>
        ```
        """;

    private static readonly string _longLine = "var s = \"" + new string('x', CodeTokenizer.MaxLineLength) + "\";";

    private const string CSharp = """
        ```cs
        // Retries the export.
        var attempts = 5;
        ```
        """;

    // A generous limit per line instead of the app's 5 s, which includes compiling the grammar: a busy machine turned a
    // line plain (CodeTokenizerTests keeps the app's limit).
    private static CodeTokenizer PatientTokenizer() => new(TimeSpan.FromMinutes(2));

    [Test]
    public async Task A_block_is_coloured_once_tokenised_and_its_text_and_copy_stay_the_same()
    {
        var (before, after, runs, keyword) = await HeadlessApp.RunAsync(async () =>
        {
            var view = new MarkdownView { Markdown = CSharp, Tokenizer = PatientTokenizer() };
            var (window, viewer) = await ShowAsync(view);
            viewer.SelectAll();
            var plain = viewer.SelectedText;
            await ColouredAsync(window, view);
            viewer.SelectAll();
            var coloured = viewer.SelectedText;
            var result = (plain, coloured, CodeRuns(view), Colour("Syntax.Keyword", Application.Current!.ActualThemeVariant));
            window.Close();
            return result;
        });

        await Assert.That(after).IsEqualTo(before);
        await Assert.That(after).Contains("// Retries the export.\nvar attempts = 5;");
        await Assert.That(string.Concat(runs.Select(r => r.Text))).IsEqualTo("// Retries the export.\nvar attempts = 5;");
        await Assert.That(runs.Any(r => r.Colour == keyword)).IsTrue();
    }

    [Test]
    public async Task A_line_too_long_to_colour_keeps_its_text()
    {
        var code = $"{_longLine}\nvar y = 2;";
        var (text, coloured) = await HeadlessApp.RunAsync(async () =>
        {
            var view = new MarkdownView { Markdown = $"```cs\n{code}\n```", Tokenizer = PatientTokenizer() };
            var (window, _) = await ShowAsync(view);
            await ColouredAsync(window, view);
            var runs = CodeRuns(view);
            window.Close();
            return (string.Concat(runs.Select(r => r.Text)), runs.Count(r => r.Colour is not null));
        });

        await Assert.That(text).IsEqualTo(code);
        await Assert.That(coloured).IsGreaterThan(0);
    }

    [Test]
    public async Task Html_in_a_code_block_is_only_text()
    {
        var (selected, runs, others) = await HeadlessApp.RunAsync(async () =>
        {
            var view = new MarkdownView { Markdown = Html, Tokenizer = PatientTokenizer() };
            var (window, viewer) = await ShowAsync(view);
            await ColouredAsync(window, view);
            viewer.SelectAll();
            var result = (viewer.SelectedText, CodeRuns(view), CodeBlock(view).Inlines!.Count(i => i is not Run));
            window.Close();
            return result;
        });

        await Assert.That(selected).Contains("<div class=\"status\"><script>alert('x')</script> <b>healthy</b></div>");
        await Assert.That(runs.Count(r => r.Colour is not null)).IsGreaterThan(1);
        await Assert.That(others).IsEqualTo(0);
    }

    [Test]
    public async Task Colours_follow_a_theme_switch()
    {
        var (dark, light, darkToken, lightToken) = await HeadlessApp.RunAsync(async () =>
        {
            var app = Application.Current!;
            var original = app.RequestedThemeVariant;
            app.RequestedThemeVariant = ThemeVariant.Dark;
            var view = new MarkdownView { Markdown = CSharp, Tokenizer = PatientTokenizer() };
            var (window, _) = await ShowAsync(view);
            await ColouredAsync(window, view);
            var inDark = CodeRuns(view).Select(r => r.Colour).ToList();
            app.RequestedThemeVariant = ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs();
            var inLight = CodeRuns(view).Select(r => r.Colour).ToList();
            app.RequestedThemeVariant = original;
            window.Close();
            return (inDark, inLight, Colour("Syntax.Comment", ThemeVariant.Dark), Colour("Syntax.Comment", ThemeVariant.Light));
        });

        await Assert.That(dark).Contains(darkToken);
        await Assert.That(light).Contains(lightToken);
        await Assert.That(light).DoesNotContain(darkToken);
    }

    [Test]
    public async Task A_block_over_the_cap_or_in_another_language_stays_plain()
    {
        var tooLong = string.Join("\n", Enumerable.Repeat("var x = 1;", CodeTokenizer.MaxLines + 1));
        var markdown = $"```cs\n{tooLong}\n```\n\n```ini\n[export]\nmaxAttempts = 5\n```";

        var coloured = await HeadlessApp.RunAsync(async () =>
        {
            var view = new MarkdownView { Markdown = markdown, Tokenizer = PatientTokenizer() };
            var (window, _) = await ShowAsync(view);
            await ColouredAsync(window, view);
            var result = view.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.FindAncestorOfType<Border>() is { } b && b.Classes.Contains("markdown-code-block"))
                .SelectMany(t => t.Inlines ?? [])
                .OfType<Run>()
                .Count(r => r.IsSet(TextElement.ForegroundProperty));
            window.Close();
            return result;
        });

        await Assert.That(coloured).IsEqualTo(0);
    }

    [Test]
    public async Task A_view_taken_away_is_collected()
    {
        var tokenizer = PatientTokenizer();
        var view = await HeadlessApp.RunAsync(async () =>
        {
            var shown = new MarkdownView { Markdown = CSharp, Tokenizer = tokenizer };
            var (window, _) = await ShowAsync(shown);
            await ColouredAsync(window, shown);
            window.Close();
            window.Content = null;
            Dispatcher.UIThread.RunJobs();
            return new WeakReference(shown);
        });

        var alive = await HeadlessApp.RunAsync(() =>
        {
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            return Task.FromResult(view.IsAlive);
        });

        await Assert.That(alive).IsFalse();
        await Assert.That(tokenizer.CachedChars).IsGreaterThan(0);
    }

    private static async Task<(Window Window, MarkdownViewer Viewer)> ShowAsync(MarkdownView view)
    {
        var window = new Window { Width = 800, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await Task.Yield();
        Dispatcher.UIThread.RunJobs();
        return (window, view.GetVisualDescendants().OfType<MarkdownViewer>().Single());
    }

    // Waits for the view's code colours job, then for it to render again and lay out (the block is coloured as it
    // comes near the visible area).
    private static async Task ColouredAsync(Window window, MarkdownView view)
    {
        if (view.Colouring is { } colouring)
        {
            await colouring;
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static TextBlock CodeBlock(MarkdownView view) =>
        view.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("markdown-code-block"))
            .GetVisualDescendants().OfType<TextBlock>().First();

    private static List<(string Text, Color? Colour)> CodeRuns(MarkdownView view) =>
        [.. CodeBlock(view).Inlines!.OfType<Run>()
            .Select(r => (r.Text ?? string.Empty, r.IsSet(TextElement.ForegroundProperty) && r.Foreground is ISolidColorBrush b ? b.Color : (Color?)null))];

    private static Color? Colour(string key, ThemeVariant theme) =>
        Application.Current!.TryGetResource(key, theme, out var value) && value is ISolidColorBrush brush ? brush.Color : null;
}
