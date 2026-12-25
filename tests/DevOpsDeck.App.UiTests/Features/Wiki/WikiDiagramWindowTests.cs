using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Wiki;

/// <summary>Diagrams in the app's window: drawn in a wiki page, opened large and closed by the keyboard and the pointer, copied, and drawn again in the other theme.</summary>
public sealed class WikiDiagramWindowTests
{
    [Test]
    public async Task A_diagram_is_opened_large_zoomed_moved_and_closed_and_the_focus_goes_back()
    {
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}; focus on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                    }
                }

                async Task PressAsync(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    Keys.Press(window, key, modifiers);
                    await Layouts.SettleAsync(window);
                }

                var page = (WikiViewModel)shell.CurrentPage!;
                page.StartAction(WikiViewModel.OpenPageAction + "/Diagrams");
                await page.WhenLoadedAsync();
                var first = await FirstDrawnAsync(window);
                var open = first.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Open");
                Check(!window.GetVisualDescendants().OfType<DiagramOverlay>().Any(), "nothing is made for the large view before one is opened");
                Check(AutomationProperties.GetName(first) == "Flowchart diagram" && AutomationProperties.GetHelpText(open)!.Contains("-->", StringComparison.Ordinal), "a screen reader has its name and text");
                Check(first.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Browse").IsVisible, "a wiki page's diagram opens in the browser");

                // By the keyboard.
                open.Focus(NavigationMethod.Tab);
                await PressAsync(Key.Enter);
                var large = test.Services.Diagram;
                Check(large.IsOpen && test.Services.IsDialogOpen, "Enter opens it, as a dialog");
                var overlay = window.GetVisualDescendants().OfType<DiagramOverlay>().Single();
                var room = overlay.GetVisualDescendants().OfType<Canvas>().Single(c => c.Name == "Room");
                var place = overlay.Place;
                Check(room.IsFocused, "it has the focus");
                Check(place.IsFitted && overlay.GetVisualDescendants().OfType<DiagramCanvas>().Single().Picture is not null, "all of it is shown");
                var fitted = place.Scale;
                for (var i = 0; i < 8; i++)
                {
                    await PressAsync(Key.Add);
                }

                Check(place.Scale > fitted * 2, "+ makes it larger");
                var x = place.X;
                await PressAsync(Key.Left);
                Check(place.X > x, "Left shows what is on the left");
                await PressAsync(Key.Subtract);
                Check(place.Scale < 4, "- makes it smaller");
                await PressAsync(Key.J);
                Check(page.SubjectName == "Diagrams", "a key of the page does nothing behind it");
                await PressAsync(Key.NumPad0);
                Check(place.IsFitted, "0 shows all of it again");

                // By the pointer.
                await Layouts.DrawnAsync(window);
                var middle = room.TranslatePoint(new Point(room.Bounds.Width / 2, room.Bounds.Height / 2), window)!.Value;
                for (var i = 0; i < 8; i++)
                {
                    window.MouseWheel(middle, new Vector(0, 1));
                }

                Check(place.Scale > fitted * 2, "the wheel makes it larger");
                var y = place.Y;
                window.MouseDown(middle, MouseButton.Left);
                window.MouseMove(middle + new Point(0, 40));
                window.MouseUp(middle + new Point(0, 40), MouseButton.Left);
                Check(Math.Abs(place.Y - y - 40) < 1, "a drag moves it");
                window.MouseMove(middle);
                Check(Math.Abs(place.Y - y - 40) < 1, "and ends with the button");

                await PressAsync(Key.Escape);
                Check(!large.IsOpen && !test.Services.IsDialogOpen, "Esc closes it");
                Check(open.IsFocused, "the focus is where it was");

                // A click, and the button that closes.
                await Layouts.DrawnAsync(window);
                var at = open.TranslatePoint(new Point(open.Bounds.Width / 2, 40), window)!.Value;
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                await Layouts.SettleAsync(window);
                Check(large.IsOpen, "a click opens it");
                Check(place.IsFitted && overlay.GetVisualDescendants().OfType<DiagramCanvas>().Single().Scale == fitted, "from the start again, all of it");
                large.CloseCommand.Execute(null);
                await Layouts.SettleAsync(window);
                Check(!large.IsOpen, "Close closes it");
            },
            startPage: "wiki");

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(19);
    }

    [Test]
    public async Task Copy_text_and_the_other_theme()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var page = (WikiViewModel)shell.CurrentPage!;
                page.StartAction(WikiViewModel.OpenPageAction + "/Diagrams");
                await page.WhenLoadedAsync();
                var first = await FirstDrawnAsync(window);
                first.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Copy").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Layouts.UntilAsync(window, () => test.Services.Actions.HasResult, "the toast");
                if (test.Services.Actions.LastResult?.Message.Contains("Copied the diagram's text", StringComparison.Ordinal) != true)
                {
                    found.Add($"the toast says {test.Services.Actions.LastResult?.Message}");
                }

                var canvas = first.GetVisualDescendants().OfType<DiagramCanvas>().Single();
                var before = canvas.Picture;
                window.RequestedThemeVariant = window.ActualThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark;
                await Layouts.UntilAsync(window, () => !ReferenceEquals(canvas.Picture, before), "the drawing in the other theme");
                window.TryFindResource("Text.Primary", window.ActualThemeVariant, out var text);
                var colour = ((ISolidColorBrush)text!).Color;
                if (!canvas.Picture!.Shapes.OfType<DiagramWords>().Any(w => w.Colour == new DiagramColour(colour.R, colour.G, colour.B)))
                {
                    found.Add($"no words in the theme's {colour}");
                }
            },
            startPage: "wiki");

        await Assert.That(problems).IsEmpty();
    }

    /// <summary>In every text of Azure DevOps, not only a wiki page; no picture is asked for, whatever the diagram names.</summary>
    [Test]
    public async Task A_diagram_in_any_text_is_no_wider_than_it_asks_for_nothing_and_says_when_it_is_not_drawn()
    {
        var asked = new List<Uri>();
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            var opened = new List<object?>();
            var wide = string.Join('\n', Enumerable.Range(0, 12).Select(i => $"n{i}[A step with words] --> n{i + 1}[A step with words]"));
            var view = new MarkdownView
            {
                Images = new NoImages(asked),
                LinkCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<Uri>(opened.Add),
                Markdown = $"""
                    ```mermaid
                    flowchart LR
                    {wide}
                    click n0 "https://outside.example.test"
                    ```

                    ::: mermaid
                    flowchart TD
                    A["<img src='https://outside.example.test/a.png'>"] --> B["![x](https://outside.example.test/b.png)"]
                    :::

                    ::: mermaid
                    flowchart TD
                    A --> B
                    :::
                    """,
            };
            var window = new Window { Content = new ScrollViewer { Content = view }, Width = 600, Height = 900 };
            window.Show();
            try
            {
                await Layouts.UntilAsync(window, () => view.GetVisualDescendants().OfType<DiagramView>().Count(IsDone) == 3, "three diagrams");
                var diagrams = view.GetVisualDescendants().OfType<DiagramView>().ToList();
                var canvas = diagrams[0].GetVisualDescendants().OfType<DiagramCanvas>().Single();
                if (canvas.Picture!.Width < 700 || canvas.Bounds.Width > 600 || diagrams[0].Bounds.Width > view.Bounds.Width)
                {
                    found.Add($"a picture of {canvas.Picture.Width} is {canvas.Bounds.Width} wide in {view.Bounds.Width}");
                }

                var small = diagrams[2].GetVisualDescendants().OfType<DiagramCanvas>().Single();
                if (Math.Abs(small.Bounds.Width - small.Picture!.Width) > 1)
                {
                    found.Add($"a small one is scaled from {small.Picture.Width} to {small.Bounds.Width}");
                }

                var why = diagrams[1].GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "Why");
                var written = diagrams[1].GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.Name == "Written");
                if (!why.IsEffectivelyVisible || !why.Text!.StartsWith("Flowchart (Mermaid), shown as its text.", StringComparison.Ordinal) || !written.Text!.Contains("outside.example.test/a.png", StringComparison.Ordinal))
                {
                    found.Add($"not drawn: {why.Text} {written.Text}");
                }

                if (diagrams.Any(d => d.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Browse").IsVisible))
                {
                    found.Add("a text without an address has Open in browser");
                }

                found.AddRange(opened.Select(o => $"opened {o}"));
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
        await Assert.That(asked).IsEmpty();
    }

    // A page is written again once the names of its mentions are read. The diagram taken away changes theme on its way out.
    [Test]
    public async Task A_text_written_again_draws_its_diagram_again_in_each_theme()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            foreach (var theme in (ThemeVariant[])[ThemeVariant.Light, ThemeVariant.Dark])
            {
                var view = new MarkdownView { Markdown = "```mermaid\nflowchart TD\nA --> B\n```" };
                var window = new Window { Content = view, Width = 700, Height = 400, RequestedThemeVariant = theme };
                window.Show();
                try
                {
                    await Layouts.UntilAsync(window, () => view.GetVisualDescendants().OfType<DiagramView>().Any(IsDone), "the diagram");
                    var before = view.GetVisualDescendants().OfType<DiagramView>().Single();
                    view.Markdown += "\n\nMore words.";
                    await Layouts.UntilAsync(window, () => view.GetVisualDescendants().OfType<DiagramView>().Any(d => d != before && IsDone(d)), "the diagram again");
                }
                catch (InvalidOperationException e)
                {
                    found.Add($"{theme}: {e.Message}");
                }
                finally
                {
                    window.Close();
                }
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    // The diagrams above the heading get their height only once they are drawn.
    [Test]
    public async Task A_heading_below_diagrams_is_at_the_top_once_they_are_drawn_and_far_ones_are_not_drawn()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            var id = Guid.NewGuid().ToString("N");
            var view = new MarkdownView
            {
                Markdown = string.Join("\n\n", Enumerable.Range(0, 30).Select(i => $"## Part {i}\n\n```mermaid\nflowchart TD\nA{id}[{i}] --> B --> C --> D --> E\n```\n\nSome words.")),
            };
            var scroll = new ScrollViewer { Content = view };
            var window = new Window { Content = scroll, Width = 700, Height = 400 };
            window.Show();
            try
            {
                await Layouts.UntilAsync(window, () => view.GetVisualDescendants().OfType<DiagramView>().Any(IsDone), "the first diagram");
                if (view.GetVisualDescendants().OfType<DiagramView>().Count() > 15)
                {
                    found.Add("diagrams far below are there already");
                }

                view.ScrollToHeading(12);
                await Layouts.UntilAsync(window, () => MarkdownImageLoads.Pending == 0 && At(12) is { } y && Math.Abs(y) <= 2, "the heading at the top");
            }
            finally
            {
                window.Close();
            }

            return found;

            double? At(int part) => view.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("markdown-h2") && t.Inlines?.Text == $"Part {part}")?.TranslatePoint(default, scroll)?.Y;
        });

        await Assert.That(problems).IsEmpty();
    }

    // Diagrams are placed off the UI thread, where no typeface can be asked: the widths reckoned there are those drawn here.
    [Test]
    public async Task Words_are_as_wide_as_they_are_reckoned_to_be()
    {
        var problems = await HeadlessApp.RunAsync(() =>
        {
            string[] said =
            [
                "Place the order", "Stock is checked", "GET /api/orders?id=1&page=2", "WAREHOUSE", "illicit little lift", "Order-API (v2.10)",
                "2026-12-24 09:41", "the quick brown fox jumps over the lazy dog", "\"quoted\" 'words' {a: [1, 2]}", "Glömt lösenord på sidan",
            ];
            var canvas = new DiagramView().GetLogicalDescendants().OfType<DiagramCanvas>().First();
            var found = new List<string>();
            foreach (var (words, size, weight) in said.SelectMany(w => new[] { (w, 11d, 500), (w, 12d, 500), (w, 12d, 600), (w, 14d, 500), (w, 14d, 600) }))
            {
                var typeface = new Typeface(canvas.Font, FontStyle.Normal, (FontWeight)weight);
                var drawn = new FormattedText(words, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, Brushes.Black).WidthIncludingTrailingWhitespace;
                var reckoned = DiagramPlaces.WidthOf(words, size, weight >= 600);
                if (drawn > (reckoned * 1.02) + 1 || drawn < (reckoned * 0.93) - 1)
                {
                    found.Add($"{words} at {size}, {weight}: {drawn:0.#}, reckoned {reckoned:0.#}");
                }
            }

            return Task.FromResult(found);
        });

        await Assert.That(problems).IsEmpty();
    }

    private static bool IsDone(DiagramView diagram) => !diagram.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "Waiting").IsVisible;

    private static async Task<DiagramView> FirstDrawnAsync(Window window)
    {
        await Layouts.UntilAsync(window, () => window.GetVisualDescendants().OfType<DiagramView>().FirstOrDefault() is { } first && IsDone(first), "the first diagram");
        await Layouts.SettleAsync(window);
        return window.GetVisualDescendants().OfType<DiagramView>().First();
    }

    private sealed class NoImages(List<Uri> asked) : IMarkdownImages
    {
        public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
        {
            asked.Add(uri);
            throw new HttpRequestException("No answer.");
        }
    }
}
