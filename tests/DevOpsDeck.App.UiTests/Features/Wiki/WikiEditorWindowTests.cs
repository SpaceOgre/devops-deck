using Avalonia;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Features.Wiki;

/// <summary>A wiki page written in the app's window: every key reaches the text, none of the page's own does, and both sides fit at every width.</summary>
public sealed class WikiEditorWindowTests
{
    private const string Alert = "/How we work/On call/When an alert comes";
    private static readonly bool[] _offAndOn = [false, true];

    [Test]
    public async Task The_keys_are_the_texts_while_a_page_is_written_and_the_text_comes_back()
    {
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var page = (WikiViewModel)shell.CurrentPage!;
                page.StartAction(WikiViewModel.OpenPageAction + Alert);
                await SettleAsync(window, page);
                TextBox Box() => window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "EntryBox");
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
                    await SettleAsync(window, page);
                }

                shell.Panes.FocusRows();
                await Layouts.SettleAsync(window);
                await PressAsync(Key.E);
                Check(page.Board.Editing.IsOpen && Box().IsFocused, "E opens the page with the keyboard in its text");
                Check(!window.GetVisualDescendants().OfType<ListBox>().Any(l => l.IsEffectivelyVisible && l.Bounds.Width > 0), "the list is hidden");
                var before = Box().Text!;

                // Letters and "/" that are keys of the page elsewhere.
                Box().CaretIndex = 0;
                window.KeyTextInput("/jne");
                await PressAsync(Key.J);
                await PressAsync(Key.N);
                Check(Box().Text == "/jne" + before && Box().IsFocused && !shell.Services.Actions.IsConfirming, "letters are written");
                (Box().SelectionStart, Box().SelectionEnd) = (1, 4);
                await PressAsync(Key.B, RawInputModifiers.Control);
                Check(Box().Text == "/**jne**" + before && Box().SelectedText == "jne", $"Ctrl+B makes it bold: {Box().Text![..12]}, selected {Box().SelectedText}");
                Check(!shell.Panes.IsListHidden, "Ctrl+B hides no pane");
                await PressAsync(Key.Z, RawInputModifiers.Control);
                Check(Box().Text == "/jne" + before, $"Ctrl+Z takes it back: {Box().Text![..12]}");
                await PressAsync(Key.F, RawInputModifiers.Control);
                Check(Box().IsFocused, "Ctrl+F does not look for a page");
                await PressAsync(Key.F5);
                Check(Box().Text == "/jne" + before && page.Board.Editing.IsOpen, "F5 leaves the text");

                // Tab: list lines that are selected; anywhere else it leaves the box.
                Box().CaretIndex = 0;
                window.KeyTextInput("- a\n- b\n");
                var list = Box().Text!;
                (Box().SelectionStart, Box().SelectionEnd) = (0, 7);
                await PressAsync(Key.Tab);
                Check(Box().Text!.StartsWith("  - a\n  - b\n", StringComparison.Ordinal) && Box().IsFocused, $"Tab moves the list in: {Box().Text![..12]}");
                await PressAsync(Key.Tab, RawInputModifiers.Shift);
                Check(Box().Text == list && Box().IsFocused, $"Shift+Tab moves it out: {Box().Text![..12]}");
                (Box().SelectionStart, Box().SelectionEnd) = (0, 7);
                await PressAsync(Key.Tab, RawInputModifiers.Shift);
                Check(Box().Text == list && !Box().IsFocused, "Shift+Tab with nothing to move out leaves the box");
                Box().Focus();
                Box().CaretIndex = 3;
                Box().ClearSelection();
                await PressAsync(Key.Tab);
                Check(Box().Text == list && !Box().IsFocused, "Tab with nothing selected leaves the box");
                Box().Text = "/jne" + before;
                Box().Focus();

                await PressAsync(Key.S, RawInputModifiers.Control);
                Check(shell.Services.Actions.Pending?.Title == "Save the page", "Ctrl+S asks");
                await PressAsync(Key.Escape);
                Check(!shell.Services.Actions.IsConfirming && page.Board.Editing.IsOpen, "Esc closes the dialog alone");
                Box().Focus();
                await PressAsync(Key.Escape);
                Check(!page.Board.Editing.IsOpen && shell.Panes.IsDetailFocused, "Esc closes the page, and the keyboard is in what is read");
                Check(window.GetVisualDescendants().OfType<AttentionBox>().Any(b => b.IsEffectivelyVisible && b.Title == page.Board.Detail.UnsavedTitle), "the page says that a text is not saved");

                shell.NavigateTo("sprints");
                await shell.WhenIdleAsync();
                shell.NavigateTo("wiki");
                await shell.WhenIdleAsync();
                page = (WikiViewModel)shell.CurrentPage!;
                page.StartAction(WikiViewModel.OpenPageAction + Alert);
                await SettleAsync(window, page);
                shell.Panes.FocusRows();
                await PressAsync(Key.E);
                Check(Box().Text == "/jne" + before, "E again has the text");
                Check(test.Handler.Requests.Count == 0, "nothing was sent past the fixtures");
            },
            startPage: "wiki");

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(17);
    }

    // The texts without a row have a list of their own above the tree, and the two are walked as one.
    [Test]
    public async Task The_texts_without_a_row_stand_above_the_tree_with_one_selection_for_both()
    {
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var page = (WikiViewModel)shell.CurrentPage!;
                await SettleAsync(window, page);
                var place = page.Board.Place!;
                var drafts = test.Services.WikiDrafts.For(page.Board.Connection.CacheKey);
                drafts.Save(new() { Page = WikiEditing.KeyOf(page.Board.Connection, place, "/Gone/A page that somebody renamed"), Base = "one", Text = "two" });
                await SettleAsync(window, page);
                ListBox List(string name) => window.GetVisualDescendants().OfType<ListBox>().Single(l => Avalonia.Automation.AutomationProperties.GetName(l) == name);
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}: {List("Not saved").SelectedItem} and {List("Pages").SelectedItem}, selected {page.SubjectName}");
                    }
                }

                var (own, tree) = (List("Not saved"), List("Pages"));
                Check(own.IsEffectivelyVisible && own.ItemCount == 1 && Boxes.Of(own, window).Bottom <= Boxes.Of(tree, window).Top, "the group stands above the tree");
                page.Board.Selection.SelectRow(page.Board.NotSaved[0]);
                shell.Panes.FocusRows();
                await SettleAsync(window, page);
                Check(own.SelectedIndex == 0 && tree.SelectedIndex < 0, "its row is selected alone");
                Keys.Press(window, Key.J, RawInputModifiers.None);
                await SettleAsync(window, page);
                Check(own.SelectedIndex < 0 && tree.SelectedIndex == 0, "j goes on into the tree");
                drafts.Remove(drafts.All.Single().Page);
                await SettleAsync(window, page);
                Check(!own.IsEffectivelyVisible && tree.SelectedIndex == 0, "without a text there is no group");
            },
            startPage: "wiki");

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(4);
    }

    // Through the link that is drawn, in a page that is there and in one that is not saved yet.
    [Test]
    public async Task A_link_to_a_heading_scrolls_how_it_will_look_and_its_address_is_never_in_the_text()
    {
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                window.Height = 420;
                var page = (WikiViewModel)shell.CurrentPage!;
                page.StartAction(WikiViewModel.OpenPageAction + "/How we work/Releasing/What a page can hold");
                await SettleAsync(window, page);
                page.StartAction("edit-wiki-page");
                await SettleAsync(window, page);
                await CheckAsync("a page that is there", "further down", "Formulas");
                page.StartAction("close-wiki-editor");

                page.StartAction("new-wiki-page");
                var asked = await test.Services.Actions.WhenConfirmingAsync();
                ((WikiNewPageForm)asked.Form!).Title = "What's new? (50 %)";
                test.Services.Actions.Confirm();
                await Layouts.UntilAsync(window, () => page.Board.Editing.IsOpen, "the new page");
                page.Board.Editing.Editor!.Text = "[[_TOC_]]\n\n[down](#the-end)\n\n" + string.Concat(Enumerable.Repeat("A line.\n\n", 40)) + "## The end\n\n" + string.Concat(Enumerable.Repeat("A line.\n\n", 40));
                await SettleAsync(window, page);
                await CheckAsync("a new page", "The end", "The end");
                await CheckAsync("a new page's own link", "down", "The end");

                async Task CheckAsync(string what, string link, string heading)
                {
                    checks++;
                    var editor = page.Board.Editing.Editor!;
                    var text = editor.Text;
                    var view = window.GetVisualDescendants().OfType<WikiEditorView>().Single();
                    var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "LookScroll");
                    var viewer = view.GetVisualDescendants().OfType<MarkdownViewer>().First();
                    scroll.Offset = default;
                    await Layouts.SettleAsync(window);
                    TextLinks.In(viewer).First(l => l.GetName() == link).GetProvider<IInvokeProvider>()!.Invoke();
                    await Layouts.UntilAsync(
                        window,
                        () => scroll.Offset.Y > 0 && viewer.GetVisualDescendants().OfType<TextBlock>()
                            .Any(t => t.Classes.Any(c => c.StartsWith("markdown-h", StringComparison.Ordinal)) && t.Inlines?.Text == heading && Math.Abs(Boxes.OrEmpty(t, scroll).Top) <= 2),
                        $"{heading} at the top in {what}");
                    if (!ReferenceEquals(page.Board.Editing.Editor, editor) || editor.Text != text || text.Contains("_wiki/wikis", StringComparison.Ordinal))
                    {
                        found.Add($"{what}: the click left the text, or changed it");
                    }
                }
            },
            startPage: "wiki");

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(3);
    }

    [Test]
    public async Task Both_sides_show_from_their_width_and_one_of_them_below_it()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var page = new WikiViewModel(fixtures.Connection, test.Services, new DevOpsDeck.App.Shared.Panes.PaneFocus());
            page.OnShown();
            await page.WhenLoadedAsync();
            page.StartAction(WikiViewModel.EditPageAction + "Sample-Project.wiki//" + Uri.EscapeDataString(Alert));
            await page.WhenLoadedAsync();
            var editor = page.Board.Editing.Editor!;
            editor.Text += "\nMore.";
            editor.Note = new WikiEditorNote("Not saved", "A long reason that needs a second line in a narrow window, which must push nothing out of it.", true);
            var view = new WikiEditorView { DataContext = editor };
            var window = new Window { Content = view, Width = 1400, Height = 700 };
            window.Show();
            try
            {
                await SettleAsync(window, page);
                var from = LayoutWidths.Token("Size.WikiEditor.BothFrom");
                Control Part(string name) => view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
                foreach (var width in LayoutWidths.Sweep(1400, 420))
                {
                    foreach (var isPreviewing in _offAndOn)
                    {
                        editor.IsPreviewing = isPreviewing;
                        Layouts.ToWidth(window, width);
                        var (write, look) = (Part("WriteSide"), Part("LookSide"));
                        var both = width >= from;
                        if (write.IsVisible != (both || !isPreviewing) || look.IsVisible != (both || isPreviewing) || Part("Sides").IsVisible == both)
                        {
                            found.Add($"{width}: the text is {write.IsVisible}, how it looks {look.IsVisible}, the choice {Part("Sides").IsVisible}");
                        }

                        foreach (var part in new[] { write, look, Part("Buttons"), Part("Formats") }.Where(p => p.IsEffectivelyVisible))
                        {
                            var at = Boxes.Of(part, view);
                            if (at.Left < 0 || at.Right > width || at.Bottom > view.Bounds.Height || at.Width < 60)
                            {
                                found.Add($"{width}: {part.Name} is at {at}");
                            }
                        }

                        if (both && Boxes.Of(look, view).Left < Boxes.Of(write, view).Right)
                        {
                            found.Add($"{width}: the sides lie over each other");
                        }

                        if (write.IsVisible && Boxes.Of(Part("EntryBox"), view).Height < 100)
                        {
                            found.Add($"{width}: the text is {Boxes.Of(Part("EntryBox"), view).Height} high");
                        }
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

    // What waits for the pause of typing is drawn at once, and a dialog that waits for an answer is no work.
    private static async Task SettleAsync(Window window, WikiViewModel page)
    {
        await page.WhenLoadedAsync();
        await Layouts.SettleAsync(window);
    }
}
