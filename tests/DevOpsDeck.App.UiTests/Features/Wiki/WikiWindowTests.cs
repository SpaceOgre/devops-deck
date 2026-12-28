using Avalonia;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Features.Wiki;

/// <summary>
/// The Wiki page in the app's window: finding a page and walking the tree by the keyboard, scrolling to a heading, and a
/// page's text with "On this page" at every width.
/// </summary>
public sealed class WikiWindowTests
{
    private const string Alert = "/How we work/On call/When an alert comes";
    private static readonly int[] _parts = [100, 3, 60];
    private static readonly double[] _otherWidths = [1600, 700, 420, 1100];

    [Test]
    public async Task A_page_is_found_walked_to_and_scrolled_by_the_keyboard_and_the_outline()
    {
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                window.Height = 420;
                var page = (WikiViewModel)shell.CurrentPage!;
                var view = window.GetVisualDescendants().OfType<WikiView>().Single();
                var search = view.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "SearchBox");
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}; focus on {Keys.Describe(window.FocusManager?.GetFocusedElement())}, selected {page.SubjectName}");
                    }
                }

                async Task PressAsync(Key key)
                {
                    Keys.Press(window, key, RawInputModifiers.None);
                    await page.WhenLoadedAsync();
                    await Layouts.SettleAsync(window);
                }

                // The tree: down to a page with pages below it, open, in, out, closed.
                shell.Panes.FocusRows();
                await Layouts.SettleAsync(window);
                await PressAsync(Key.J);
                Check(page.SubjectName == "How we work", "j selects the next page");
                await PressAsync(Key.Right);
                Check(page.Board.Rows.Any(r => r.Page.Title == "On call"), "Right opens the level");
                await PressAsync(Key.Right);
                Check(page.SubjectName == "Code review", "Right again goes in");
                await PressAsync(Key.Left);
                Check(page.SubjectName == "How we work", "Left goes to the page above");
                await PressAsync(Key.Left);
                Check(page.Board.Rows.All(r => r.Page.Title != "On call"), "Left closes the level");

                // Finding: "/" to the box, Esc back to the row, Enter to the first page found.
                window.KeyTextInput("/");
                await Layouts.SettleAsync(window);
                Check(search.IsFocused && string.IsNullOrEmpty(search.Text), "/ focuses the box and is not written in it");
                await PressAsync(Key.Escape);
                Check(!search.IsFocused && shell.Panes.IsListFocused, "Esc gives the keyboard back to the list");
                window.KeyTextInput("/");
                window.KeyTextInput("alert");
                await page.WhenLoadedAsync();
                await Layouts.SettleAsync(window);
                Check(page.Board.Rows.Count > 0 && page.Board.IsFinding, "typing finds");
                await PressAsync(Key.Enter);
                Check(!search.IsFocused && page.SubjectName == "When an alert comes", "Enter goes to the first page found");

                // Scrolling: a line of "On this page", and a link's heading on a page that is open.
                var reader = view.GetVisualDescendants().OfType<WikiPageView>().Single();
                var scroll = reader.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Scroll");
                Check(scroll.Offset.Y == 0, "a page opens at its top");
                page.Board.Detail.Headings[^1].GoTo.Execute(null);
                await Layouts.SettleAsync(window);
                Check(scroll.Offset.Y > 0, "a line of On this page scrolls");
                page.StartAction(WikiViewModel.OpenPageAction + "/Welcome");
                await page.WhenLoadedAsync();
                await Layouts.SettleAsync(window);
                Check(scroll.Offset.Y == 0, "the next page opens at its top");
            },
            startPage: "wiki",
            width: 1100);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(12);
    }

    // Through the link that is drawn: MarkView keeps "#x" for itself, and scrolls a viewer that stands still.
    [Test]
    public async Task A_link_to_a_heading_of_the_page_scrolls_to_it()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                window.Height = 420;
                var page = (WikiViewModel)shell.CurrentPage!;
                page.StartAction(WikiViewModel.OpenPageAction + "/How we work/Releasing/What a page can hold");
                await page.WhenLoadedAsync();
                await Layouts.SettleAsync(window);
                var reader = window.GetVisualDescendants().OfType<WikiPageView>().Single();
                var scroll = reader.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Scroll");
                var viewer = reader.GetVisualDescendants().OfType<MarkdownViewer>().First();
                bool AtTop(string heading) => viewer.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Classes.Any(c => c.StartsWith("markdown-h", StringComparison.Ordinal)) && t.Inlines?.Text == heading && Math.Abs(Boxes.OrEmpty(t, scroll).Top) <= 2);
                if (scroll.Offset.Y != 0)
                {
                    found.Add("the page does not open at its top");
                }

                // One of the contents, and one written in the text.
                foreach (var (link, heading) in new[] { ("People and work items", "People and work items"), ("further down", "Formulas") })
                {
                    TextLinks.In(viewer).First(l => l.GetName() == link).GetProvider<IInvokeProvider>()!.Invoke();
                    await Layouts.UntilAsync(window, () => AtTop(heading), $"{heading} at the top after {link}");
                }
            },
            startPage: "wiki",
            width: 1100);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_heading_asked_for_before_the_page_beside_is_drawn_is_scrolled_to()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                window.Height = 420;
                shell.StartAction("open-beside:wikipage:Sample-Project.wiki//" + Uri.EscapeDataString(Alert));
                shell.SidePane.ActiveTab!.StartAction("go-to:restart-one-app");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var scroll = window.GetVisualDescendants().OfType<WikiPageView>().Single().GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Scroll");
                if (scroll.Offset.Y <= 0)
                {
                    found.Add($"at {scroll.Offset.Y} of {scroll.Extent.Height}, seen {scroll.Viewport.Height}");
                }
            },
            startPage: "sprints");

        await Assert.That(problems).IsEmpty();
    }

    // Long paragraphs wrap anew at another width, so everything below them moves.
    [Test]
    public async Task The_heading_at_the_top_stays_there_when_the_text_is_given_another_width()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            var text = string.Join("\n\n", Enumerable.Range(0, 60).Select(i => $"## Part {i}\n\n{string.Concat(Enumerable.Repeat("Some words of the part. ", 40))}"));
            var view = new MarkdownView { Markdown = text };
            var scroll = new ScrollViewer { Content = view };
            var window = new Window { Content = scroll, Width = 700, Height = 500 };
            window.Show();
            try
            {
                await Layouts.SettleAsync(window);
                view.ScrollToHeading(30);
                bool AtTop() => view.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Classes.Contains("markdown-h2") && Math.Abs(Boxes.OrEmpty(t, scroll).Top) <= 2 && t.Inlines?.Text == "Part 30");
                await Layouts.UntilAsync(window, AtTop, "part 30 at the top");
                foreach (var width in _otherWidths)
                {
                    var restore = view.KeepPlace();
                    Layouts.ToWidth(window, width);
                    await Layouts.SettleAsync(window);
                    restore();
                    await Layouts.UntilAsync(window, AtTop, $"part 30 still at the top at {width}");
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
    public async Task A_heading_in_a_closed_section_opens_it()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            var filler = string.Join("\n\n", Enumerable.Repeat("Some words.", 40));
            var view = new MarkdownView { Markdown = $"# First\n\n{filler}\n\n<details>\n<summary>More</summary>\n\n## Inside\n\n{filler}\n\n</details>\n\n{filler}" };
            var scroll = new ScrollViewer { Content = view };
            var window = new Window { Content = scroll, Width = 700, Height = 400 };
            window.Show();
            try
            {
                await Layouts.SettleAsync(window);
                view.ScrollToHeading(1);
                await Layouts.UntilAsync(
                    window,
                    () => view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Classes.Contains("markdown-h2") && Math.Abs(Boxes.OrEmpty(t, scroll).Top) <= 2),
                    "the heading inside at the top");
                if (!view.GetVisualDescendants().OfType<MarkdownDetails>().Single().IsExpanded)
                {
                    found.Add("the section is closed");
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
    public async Task Pictures_that_did_not_come_are_asked_for_again_when_the_text_is_drawn_again()
    {
        var asked = 0;
        await HeadlessApp.RunAsync(async () =>
        {
            var images = () => new CountedImages(() => asked++);
            var view = new MarkdownView { Images = images(), Markdown = "![one](https://example.test/a.png)" };
            var window = new Window { Content = view, Width = 700, Height = 400 };
            window.Show();
            try
            {
                await Layouts.UntilAsync(window, () => asked == 1, "the picture to be asked for");
                view.Images = images();
                view.RenderAgain();
                await Layouts.UntilAsync(window, () => asked == 2, "the picture to be asked for again");
            }
            finally
            {
                window.Close();
            }

            return true;
        });

        await Assert.That(asked).IsEqualTo(2);
    }

    private sealed class CountedImages(Action asked) : IMarkdownImages
    {
        public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
        {
            asked();
            throw new HttpRequestException("No answer.");
        }
    }

    // A long text is drawn as it comes near: the way to its last heading passes what is not there yet.
    [Test]
    public async Task A_heading_far_down_a_long_text_comes_to_the_top()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            var text = string.Join("\n\n", Enumerable.Range(0, 120).Select(i => $"## Part {i}\n\n{string.Concat(Enumerable.Repeat("Some words of the part. ", 30))}\n\n| A | B |\n| --- | --- |\n| 1 | 2 |"));
            var view = new MarkdownView { Markdown = text };
            var scroll = new ScrollViewer { Content = view };
            var window = new Window { Content = scroll, Width = 700, Height = 500 };
            window.Show();
            try
            {
                await Layouts.SettleAsync(window);
                foreach (var part in _parts)
                {
                    view.ScrollToHeading(part);
                    bool AtTop() => view.GetVisualDescendants().OfType<TextBlock>()
                        .Any(t => t.Classes.Contains("markdown-h2") && Math.Abs(Boxes.OrEmpty(t, scroll).Top) <= 2 && t.Inlines?.Text == $"Part {part}");
                    await Layouts.UntilAsync(window, AtTop, $"part {part} at the top");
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

    // One window: the two buttons from wide to narrow, by their keys, beside, and the place read kept through both.
    [Test]
    public async Task Full_width_and_On_this_page_are_chosen_from_the_row_and_by_W_and_T()
    {
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var page = (WikiViewModel)shell.CurrentPage!;
                page.StartAction(WikiViewModel.OpenPageAction + "/How we work/Releasing/What a page can hold");
                await page.WhenLoadedAsync();
                await Layouts.SettleAsync(window);
                var reader = window.GetVisualDescendants().OfType<WikiPageView>().Single();
                var scroll = reader.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Scroll");
                var outline = reader.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Outline");
                var text = reader.GetVisualDescendants().OfType<MarkdownView>().Single(t => t.Name == "Text");
                var row = reader.GetVisualDescendants().OfType<ActionRow>().Single();
                var readable = LayoutWidths.Token("Size.PaneContent.Max");
                ActionButton Button(string key) => row.Children.OfType<ActionButton>().Single(b => b.Keys == key);
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}; pane {reader.Bounds.Width}, text {text.Bounds.Width}, at {scroll.Offset.Y}");
                    }
                }

                async Task PressAsync(Key key)
                {
                    Keys.Press(window, key, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                }

                double Right(Control control) => Boxes.Of(control, reader).Right;

                // Wide, as it was: the readable width, both buttons at the row's end, after More.
                Check(reader.Bounds.Width > readable + 48 && text.Bounds.Width < readable, "the readable width to begin with");
                Check(Button("W") is { IsVisible: true, Text: "Full width" } && Button("T") is { IsVisible: true, Text: "Hide “On this page”" }, "the two buttons");
                var more = row.GetVisualDescendants().OfType<ActionMenuButton>().Single(b => b.Text == "More");
                Check(Boxes.Of(more, reader).Right < Boxes.Of(Button("W"), reader).Left && Math.Abs(Right(Button("T")) - Right(row)) < 1, "they stand at the right end");

                // Tab goes as they stand: More, then the two.
                more.FocusOpener();
                await PressAsync(Key.Tab);
                Check(Button("W").IsFocused, $"Tab after More reaches the width: {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                shell.Panes.FocusRows();
                await Layouts.SettleAsync(window);

                // The place read stays through the width: a heading in the middle, at the top.
                page.Board.Detail.GoTo("a-wide-table");
                await Layouts.SettleAsync(window);
                TextBlock Heading() => text.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Any(c => c.StartsWith("markdown-h", StringComparison.Ordinal)) && t.Inlines?.Text == "A wide table");
                bool AtTop() => Math.Abs(Boxes.OrEmpty(Heading(), scroll).Top) <= 24;
                await Layouts.UntilAsync(window, () => AtTop(), "the heading at the top");
                var narrower = text.Bounds.Width;
                await PressAsync(Key.W);
                await Layouts.UntilAsync(window, () => AtTop(), "the heading still at the top in full width");
                Check(text.Bounds.Width > narrower && Math.Abs(Right(outline) - (reader.Bounds.Width - 24)) < 1, $"full width takes the text and the outline to the edges: {Right(outline)}");
                Check(Button("W").Text == "Readable width" && Math.Abs(Right(Button("T")) - (reader.Bounds.Width - 24)) < 1, "the header too");
                await PressAsync(Key.T);
                await Layouts.UntilAsync(window, () => AtTop(), "the heading still at the top without On this page");
                Check(!outline.IsVisible && Button("T").Text == "Show “On this page”", "T hides it");
                Check(shell.Panes.IsListFocused, "the focus stays");
                Check(test.Services.Settings.Current.WikiOptions is { FullWidth: true, HideOutline: true }, "both are kept");
                await PressAsync(Key.W);
                await PressAsync(Key.T);
                await Layouts.UntilAsync(window, () => AtTop(), "the heading at the top as it was");
                Check(outline.IsVisible && text.Bounds.Width < readable, "back as it was");

                // Narrow: they go into More before the others do, and T does nothing without the room.
                var least = LayoutWidths.Token("Size.PageOutline.PaneMin");
                foreach (var width in LayoutWidths.Sweep(1900, 1000, LayoutWidths.PaneContentFull()))
                {
                    Layouts.ToWidth(window, width);
                    var buttons = row.Children.OfType<ActionButton>().ToList();
                    var (edit, sub, link) = (buttons[0], buttons[1], buttons[2]);
                    var ours = new[] { Button("W"), Button("T") }.Where(b => ActionRow.GetIsOffered(b)).ToList();
                    Check(ActionRow.GetIsOffered(Button("T")) == reader.Bounds.Width >= least, $"{width}: T by the outline's room");
                    Check(ActionRow.GetIsOffered(Button("W")) == reader.Bounds.Width > readable + 48, $"{width}: W by the readable width");
                    Check(!ours.Any(b => b.IsVisible) || (sub.IsVisible && link.IsVisible), $"{width}: ours leave first");
                    Check(ours.All(b => !b.IsVisible || Right(b) <= reader.Bounds.Width - 23), $"{width}: nothing outside");
                    Check(ours.All(b => b.IsVisible || row.MoreEntries.Any(e => e.Keys == b.Keys && e.Text == b.Text)), $"{width}: in More with its key");
                    Check(edit.IsVisible, $"{width}: Edit stays");
                }

                Layouts.ToWidth(window, 1000);
                await PressAsync(Key.T);
                Check(!test.Services.Settings.Current.WikiOptions.HideOutline, "T does nothing without the room");

                // Beside: the same keys, and the choice reaches both.
                window.Width = 1900;
                shell.StartAction("open-beside:wikipage:Sample-Project.wiki//" + Uri.EscapeDataString(Alert));
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var beside = (WikiPageViewModel)shell.SidePane.ActiveTab!.Content;
                shell.Panes.Focus(Pane.Side);
                await Layouts.SettleAsync(window);
                Check(!beside.OffersWidth && !beside.StartAction(WikiActions.WidthName), "a narrow pane beside offers no width");

                // Full width chosen elsewhere reaches the pane beside, whose W then goes back for both.
                test.Services.Settings.Update(s => s with { Wiki = s.WikiOptions with { FullWidth = true } });
                await Layouts.SettleAsync(window);
                Check(beside is { IsFullWidth: true, OffersWidth: true }, "full width reaches the pane beside");
                shell.Panes.Focus(Pane.Side);
                await Layouts.SettleAsync(window);
                await PressAsync(Key.W);
                Check(!beside.IsFullWidth && !page.Board.Detail.IsFullWidth, "W beside goes back for both");
            },
            startPage: "wiki",
            width: 1900);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsGreaterThan(60);
    }

    [Test]
    public async Task On_this_page_stands_beside_the_text_from_its_width_and_nothing_lies_over_or_outside()
    {
        var (problems, widths) = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var page = new WikiViewModel(fixtures.Connection, test.Services, new PaneFocus());
            page.OnShown();
            await page.WhenLoadedAsync();
            page.StartAction(WikiViewModel.OpenPageAction + Alert);
            await page.WhenLoadedAsync();
            var view = new WikiPageView { DataContext = page.Board.Detail };
            var window = new Window { Content = view, Width = 1300, Height = 800 };
            window.Show();
            try
            {
                await Layouts.SettleAsync(window);
                var outline = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Outline");
                var text = view.GetVisualDescendants().OfType<MarkdownView>().Single(t => t.Name == "Text");
                var least = LayoutWidths.Token("Size.PageOutline.PaneMin");
                var swept = LayoutWidths.Sweep(1300, 320, LayoutWidths.PaneContentFull());
                foreach (var width in swept)
                {
                    Layouts.ToWidth(window, width);
                    var words = Boxes.Of(text, view);
                    if (outline.IsVisible != width >= least)
                    {
                        found.Add($"{width}: On this page is {(outline.IsVisible ? "shown" : "left out")}");
                    }

                    if (words.Right > width || words.Width < 200)
                    {
                        found.Add($"{width}: the text is at {words}");
                    }

                    if (outline.IsVisible && (Boxes.Of(outline, view) is var beside && (beside.Left < words.Right || beside.Right > width)))
                    {
                        found.Add($"{width}: On this page is at {beside}, the text at {words}");
                    }
                }

                return (found, swept.Count);
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(problems).IsEmpty();
        await Assert.That(widths).IsGreaterThan(40);
    }
}
