using System.Text.Json.Nodes;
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
                Check(page.Library.VisibleRows.Count == 4 && Cursor() == "Log.Level", "typing filters and puts the cursor on what is found");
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

    [Test]
    public async Task A_group_of_thousands_stays_where_it_was_scrolled_and_draws_only_what_is_in_view()
    {
        const int Count = 2000;
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var page = (PipelinesViewModel)shell.CurrentPage!;
                shell.StartAction("view:library");
                await shell.WhenIdleAsync();
                shell.StartAction("select-group:18");
                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<LibraryDetailView>().Single();
                var (scroll, table) = (view.FindControl<ScrollViewer>("Scroll")!, view.FindControl<ItemsControl>("Variables")!);
                int Drawn() => table.GetRealizedContainers().Count();
                bool IsInView(string name) => table.GetVisualDescendants().OfType<MarkedText>().Any(t => t.IsEffectivelyVisible && t.Content?.Text == name && Boxes.Visible(t, scroll).Height > 1);
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}; {Drawn()} rows made, scrolled to {scroll.Offset.Y} of {scroll.Extent.Height}, cursor on {(page.Library.Detail.Links.Current?.Value as LibraryVariableRow)?.Variable.Name}");
                    }
                }

                Check(page.Library.Detail.Variables.Count == Count, "every variable is there");
                Check(Drawn() is > 10 and < 200, "only the rows in view are made");

                // The cursor is far down: the pane scrolls to it, and shows it.
                page.Panes.Focus(Pane.Detail);
                page.Library.Detail.StartAction("select-variable:Name.1500");
                await Layouts.SettleAsync(window);
                Check(IsInView("Name.1500") && Drawn() < 200, "the pane scrolls to the cursor");

                // Then the person scrolls on and selects some text; a refresh changes neither, also when a value is new.
                scroll.Offset = new Vector(0, scroll.Offset.Y - 3000);
                await Layouts.SettleAsync(window);
                var at = scroll.Offset.Y;
                var text = table.GetVisualDescendants().OfType<MarkedText>().First(t => t.IsEffectivelyVisible && Boxes.Visible(t, scroll).Height > 10);
                (text.SelectionStart, text.SelectionEnd) = (0, 4);
                var selected = text.SelectedText;
                shell.Refresh();
                await test.Services.Sync.WhenSettledAsync();
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                Check(Math.Abs(scroll.Offset.Y - at) < 1 && !IsInView("Name.1500"), "a refresh leaves the pane where it was scrolled");
                Check(selected.Length == 4 && text.SelectedText == selected && text.IsEffectivelyVisible, "a refresh leaves the text selection");

                // A letter in the filter marks the rows there are, and makes no new ones.
                var rows = page.Library.Detail.Variables.ToList();
                shell.StartAction("filter:text=name.17");
                await Layouts.SettleAsync(window);
                Check(page.Library.Detail.Variables.SequenceEqual(rows), "the filter keeps the rows");
                Check(IsInView("Name.1700") || IsInView("Name.17"), "the pane scrolls to what the filter found");
                Check(Drawn() < 200, "the filter makes no more rows");

                // Another group is shown from its top.
                shell.StartAction("filter:text=");
                scroll.Offset = new Vector(0, 5000);
                await Layouts.SettleAsync(window);
                shell.StartAction("select-group:17");
                await Layouts.SettleAsync(window);
                Check(scroll.Offset.Y == 0, "another group is shown from its top");
            },
            before: fixtures => fixtures.Capture.MapBody = (uri, text) =>
            {
                if (!uri.Contains("/_apis/distributedtask/variablegroups", StringComparison.Ordinal))
                {
                    return text;
                }

                var answer = JsonNode.Parse(text)!;
                answer["value"]!.AsArray().Single(g => (int)g!["id"]! == 18)!["variables"] = new JsonObject(
                    Enumerable.Range(0, Count).Select(i => KeyValuePair.Create($"Name.{i:0000}", (JsonNode?)new JsonObject { ["value"] = $"value {i}" })));
                return answer.ToJsonString();
            },
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(9);
    }

    [Test]
    public async Task A_kept_group_says_why_and_goes_when_another_is_clicked()
    {
        var gone = false;
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var page = (PipelinesViewModel)shell.CurrentPage!;
                shell.StartAction("view:library");
                await shell.WhenIdleAsync();
                shell.StartAction("select-group:18");
                gone = true;
                shell.Refresh();
                await test.Services.Sync.WhenSettledAsync();
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                List<LibraryRow> Rows() => [.. window.GetVisualDescendants().OfType<LibraryRow>().Where(r => r.IsEffectivelyVisible)];
                LibraryRow Row(string name) => Rows().Single(r => ((LibraryRowViewModel)r.DataContext!).Name == name);
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}; selected {page.SubjectName}, rows {string.Join(", ", Rows().Select(r => ((LibraryRowViewModel)r.DataContext!).Name))}");
                    }
                }

                var kept = Row("orders-api Test");
                Check(kept.GetVisualDescendants().OfType<Badge>().Any(b => b.IsEffectivelyVisible && b.Text == "No longer in this list"), "the row says why");
                Check(kept.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "orders-api Test" && t.Classes.Contains("muted")), "it is muted");

                var at = Boxes.Of(Row("shared"), window).Center;
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                await Layouts.SettleAsync(window);
                Check(page.SubjectName == "shared" && Rows().Count == 5, "a click on another row lets it go");
                var list = window.GetVisualDescendants().OfType<VirtualizedListBox>().Single(l => l.Name == "LibraryList");
                Check(list.SelectedItem == page.Library.Detail.Selected, "the clicked row is the one highlighted");
            },
            before: fixtures => fixtures.Capture.MapBody = (uri, text) =>
            {
                if (!gone || !uri.Contains("/_apis/distributedtask/variablegroups", StringComparison.Ordinal))
                {
                    return text;
                }

                var answer = JsonNode.Parse(text)!;
                var groups = answer["value"]!.AsArray();
                groups.Remove(groups.Single(g => (int)g!["id"]! == 18));
                return answer.ToJsonString();
            },
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(4);
    }
}
