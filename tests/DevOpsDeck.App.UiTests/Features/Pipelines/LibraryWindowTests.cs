using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>The Pipelines page's Library in the app's window: its filter box, the cursor by key and by click, the footer, and its table at every width.</summary>
public sealed class LibraryWindowTests
{
    [Test]
    public async Task The_library_is_filtered_walked_and_copied_from_by_keyboard_and_pointer()
    {
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var page = (PipelinesViewModel)shell.CurrentPage!;
                var view = window.GetVisualDescendants().OfType<PipelinesView>().Single();
                var box = view.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "LibrarySearchBox");
                var footer = window.GetVisualDescendants().OfType<PaneFooter>().Single(f => f.IsEffectivelyVisible);
                var clipboard = (RecordingClipboard)test.Services.Clipboard;
                string? Cursor() => (page.Library.Detail.Links.Current?.Value as LibraryVariableRow)?.Variable.Name;
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}; focus on {Keys.Describe(window.FocusManager?.GetFocusedElement())}, cursor on {Cursor()}, selected {page.SubjectName}, copied {clipboard.Copied.LastOrDefault()}");
                    }
                }

                async Task PressAsync(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    Keys.Press(window, key, modifiers);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                await PressAsync(Key.D3, RawInputModifiers.Control);
                Check(page.IsLibraryView && shell.Panes.IsListFocused, "Ctrl+3 shows the library with the list focused");
                await PressAsync(Key.J);
                Check(page.SubjectName == "orders-api Production", "j selects the next group");

                window.KeyTextInput("/");
                await Layouts.SettleAsync(window);
                Check(box.IsFocused && string.IsNullOrEmpty(box.Text), "/ focuses the library's box and is not written in it");
                window.KeyTextInput("log.level");
                await Layouts.SettleAsync(window);
                Check(page.Library.VisibleRows.Count == 3 && Cursor() == "Log.Level", "typing filters and puts the cursor on what is found");
                Check(view.GetVisualDescendants().OfType<MarkedText>().Count(t => t.IsEffectivelyVisible && t.Inlines is { Count: > 0 }) == 1, "what is found is marked");
                await PressAsync(Key.Escape);
                Check(!box.IsFocused && shell.Panes.IsListFocused, "Esc gives the keyboard back to the list");

                // The pane: its keys walk the variables, and the footer says so.
                await PressAsync(Key.Enter);
                Check(shell.Panes.IsDetailFocused, "Enter goes to the pane");
                Check(footer.Hints is { LinksText: "variables", EnterText: "copy value", ShowsLinkKeys: true, ShowsBrowserKey: false }, "the footer names the variables");
                await PressAsync(Key.K);
                Check(Cursor() == "Feature.Synonyms", "k goes to the variable above");
                await PressAsync(Key.J);
                await PressAsync(Key.Enter);
                Check(clipboard.Copied.LastOrDefault() == "Warning", "Enter copies the value");

                // A click anywhere in a variable's row, its value too.
                var value = view.GetVisualDescendants().OfType<MarkedText>().Single(t => t.IsEffectivelyVisible && t.Content?.Text == "orders-v3");
                var at = Boxes.Of(value, window).Position + new Point(3, 3);
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                await Layouts.SettleAsync(window);
                Check(Cursor() == "Search.Index" && shell.Panes.IsDetailFocused, "a click puts the cursor on the variable");
                await PressAsync(Key.C, RawInputModifiers.Control);
                Check(clipboard.Copied.LastOrDefault() == "orders-v3", "Ctrl+C copies the value under the cursor");

                shell.StartAction("view:runs");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                Check(footer.Hints is { LinksText: "links", EnterText: "beside" }, "the runs' footer names links again");
            },
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(13);
    }

    [Test]
    public async Task The_variables_are_whole_at_every_width()
    {
        var checks = 0;
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var page = new PipelinesViewModel(fixtures.Connection, test.Services);
            page.StartAction("view:library");
            page.OnShown();
            await page.WhenLoadedAsync();
            page.StartAction("select-group:17");
            var view = new LibraryDetailView { DataContext = page.Library.Detail };
            var window = new Window { Content = view, Width = 1200, Height = 900 };
            window.Show();
            foreach (var width in LayoutWidths.Sweep(1200, 300, LayoutWidths.PaneContentFull()))
            {
                Layouts.ToWidth(window, width);
                var table = view.FindControl<ItemsControl>("Variables")!;
                var texts = table.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Badge && c.IsEffectivelyVisible).ToList();
                checks += texts.Count > 20 ? 1 : 0;
                foreach (var text in texts)
                {
                    var bounds = Boxes.Of(text, view);
                    if (bounds.Right > width + 0.5 || Boxes.Visible(text, view).Width < bounds.Width - 0.5)
                    {
                        found.Add($"{width}: {text.GetType().Name} at {bounds} is cut");
                    }
                }

                foreach (var row in table.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("variable")))
                {
                    var parts = row.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Badge && c.IsEffectivelyVisible && c.FindAncestorOfType<Badge>() is null).Select(c => Boxes.Of(c, view)).ToList();
                    if (parts.SelectMany((a, i) => parts.Skip(i + 1).Select(b => a.Deflate(0.5).Intersects(b.Deflate(0.5)))).Any(overlap => overlap))
                    {
                        found.Add($"{width}: parts of a row overlap");
                    }
                }
            }

            window.Close();
            return found;
        });

        await Assert.That(problems.Take(10)).IsEmpty();
        await Assert.That(checks).IsGreaterThan(20);
    }
}
