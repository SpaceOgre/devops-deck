using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.UiTests.Support;
using DevOpsDeck.Phone.Reading;
using DevOpsDeck.PhoneUi.Controls;
using Markdig.Extensions.Tables;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// The phone's selection finds the pieces of a text by itself (<see cref="TextPieces"/>, linked from the Android project, which no
/// test can run). What it copies of a whole text is what MarkView copies of it, so a change of theirs after an upgrade fails here.
/// </summary>
public class TextPiecesTests
{
    private const string Table = "| Name | Days |\n|---|---:|\n| **web** and more | 3 |\n| | `x` |";

    private const string Everything = $$"""
        # Rollout

        Two *lines* of a paragraph
        with a [link](https://example.com/docs), `code`, a path src/Orders.Api/Generated/Prices/PriceTables.cs and ~~old~~.

        Ask @<5a3c1e00-0000-4000-8000-000000000001> about #4102.

        - one
          and more of it
          1. first
          2. second
        - [x] done
        - [ ] open

        > Quoted
        >
        > twice

        {{Table}}

        ```csharp
        var a = 1;

        return a;
        ```

            indented

        <details open><summary>More of it</summary>

        Inside, with a list:

        - three

        </details>

        <details><summary>Closed</summary>

        Not in sight

        </details>

        ---

        ![a picture](https://example.com/a.png) :tada:

        ```mermaid
        flowchart LR
          a --> b
        ```

        The end.
        """;

    [Test]
    public async Task The_whole_text_is_copied_as_MarkView_copies_it()
    {
        var far = string.Join("\n\n", Enumerable.Range(1, 300).Select(i => $"Paragraph {i} of a long page."));
        List<(string Name, string Text)> texts = [("everything", Everything), ("long", far), .. TextsOf("wiki", "content"), .. TextsOf("pullrequests", "description", "content")];
        await Assert.That(texts.Count).IsGreaterThan(20);

        var copied = await HeadlessApp.RunAsync(() =>
        {
            var view = new MarkdownView { Mentions = new Mentioned() };
            var window = new Window { Width = 400, Height = 600, Content = new ScrollViewer { Content = view } };
            window.Show();
            List<(string Name, string Ours, string Theirs)> all = [];
            foreach (var (name, text) in texts)
            {
                view.Markdown = text;
                Dispatcher.UIThread.RunJobs();
                all.Add((name, Ours(view), Theirs(view)));
            }

            window.Close();
            return Task.FromResult(all);
        });

        foreach (var (name, ours, theirs) in copied)
        {
            // Theirs has a line's end after a last block that is copied as a whole, where nothing follows.
            await Assert.That(ours).IsEqualTo(theirs.TrimEnd('\n')).Because(name);
        }

        var whole = copied[0].Ours;
        await Assert.That(whole).Contains("src/Orders.Api/Generated/Prices/PriceTables.cs").And.Contains("Name\tDays\nweb and more\t3\n").And.Contains("Inside, with a list:");
        await Assert.That(whole).Contains("Ask @Alex Example about #4102.").And.Contains("a --> b");
        await Assert.That(whole).DoesNotContain("Not in sight");
        await Assert.That(copied[1].Ours).StartsWith("Paragraph 1 of").And.EndsWith("Paragraph 300 of a long page.");
        await Assert.That(copied).Count().IsEqualTo(texts.Count);
    }

    /// <summary>On a wiki page a table that is wider than the phone is in something that moves it, where MarkView does not find it.</summary>
    [Test]
    public async Task A_table_that_moves_sideways_is_copied_too()
    {
        var (ours, theirs) = await HeadlessApp.RunAsync(() =>
        {
            var view = new MarkdownView { Markdown = $"Before\n\n{Table}\n\nAfter", Own = new Moved() };
            var window = new Window { Width = 400, Height = 600, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var both = (Ours(view), Theirs(view));
            window.Close();
            return Task.FromResult(both);
        });

        await Assert.That(ours).IsEqualTo("Before\nName\tDays\nweb and more\t3\n\tx\nAfter");
        await Assert.That(theirs).IsEqualTo("Before\nAfter");
    }

    [Test]
    public async Task A_title_is_one_piece_and_so_is_a_text_that_could_not_be_drawn()
    {
        var (title, plain) = await HeadlessApp.RunAsync(() =>
        {
            var view = new MarkdownView { Markdown = "# Title\n\n**bold**", Prepare = _ => throw new InvalidOperationException("The renderer failed.") };
            var window = new Window { Width = 400, Height = 600, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var both = (Ours(new TextBlock { Text = "Index work item tags" }), Ours(view));
            window.Close();
            return Task.FromResult(both);
        });

        await Assert.That(title).IsEqualTo("Index work item tags");
        await Assert.That(plain).IsEqualTo("# Title\n\n**bold**");
    }

    /// <summary>The different texts under these names in the answers of the fixtures' folder.</summary>
    private static IEnumerable<(string Name, string Text)> TextsOf(string folder, params string[] names) =>
        Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", folder), "*.json", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .SelectMany(file =>
            {
                using var json = JsonDocument.Parse(File.ReadAllText(file));
                return In(json.RootElement, names).Select(text => (Name: Path.GetFileName(file), Text: text)).ToList();
            })
            .DistinctBy(t => t.Text);

    private static IEnumerable<string> In(JsonElement json, string[] names) => json.ValueKind switch
    {
        JsonValueKind.Array => json.EnumerateArray().SelectMany(item => In(item, names)),
        JsonValueKind.Object => json.EnumerateObject().SelectMany(p =>
            p.Value.ValueKind == JsonValueKind.String && names.Contains(p.Name) ? [p.Value.GetString()!] : In(p.Value, names)),
        JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null or JsonValueKind.Undefined => [],
    };

    private static string Ours(Control text)
    {
        var whole = new SelectableText([.. TextPieces.Of(text).Select(p => p.Piece)]);
        return whole.Copy(whole.All);
    }

    private static string Theirs(MarkdownView view)
    {
        var viewer = TextPieces.Viewer(view)!;
        viewer.SelectAll();
        var text = PathBreaksExtension.Strip(viewer.SelectedText);
        viewer.ClearSelection();
        return text;
    }

    /// <summary>A link's address is where it leads, and what is not a web address has none.</summary>
    [Test]
    public async Task The_links_of_a_text_are_known_with_their_places()
    {
        var links = await HeadlessApp.RunAsync(() =>
        {
            var view = new MarkdownView { Markdown = "See **[the *page*](https://example.com/docs)** and <https://example.com/x>, not [this](file:///c:/a)." };
            var window = new Window { Width = 400, Height = 600, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var piece = TextPieces.Of(view).Single().Piece;
            window.Close();
            return Task.FromResult(piece.Links!.Select(l => (piece.Text[l.Part.Start..l.Part.End], l.Address)).ToList());
        });

        await Assert.That(links).IsEquivalentTo([("the page", "https://example.com/docs"), ("https://example.com/x", "https://example.com/x")]);
    }

    private sealed class Mentioned : IMarkdownMentions
    {
        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public MarkdownMention? Find(MentionKind kind, int id) =>
            kind == MentionKind.WorkItem ? new(kind, id, "Write the CSV writer", "Icon.Task", null, "Active", null, StatusKind.Running) : null;

        public MarkdownPerson? FindPerson(Guid id) => new(id, new(id.ToString("D"), "Alex Example"));
    }

    private sealed class Moved : IMarkViewExtension
    {
        public void Register(AvaloniaRenderer renderer) => renderer.ObjectRenderers.Insert(0, new Tables());

        private sealed class Tables : AvaloniaObjectRenderer<Table>
        {
            private readonly WeightedTableRenderer _inner = new();

            protected override void Write(AvaloniaRenderer renderer, Table obj)
            {
                var holder = new StackPanel();
                renderer.Push(holder);
                _inner.Write(renderer, obj);
                renderer.Pop();
                var table = holder.Children[0];
                holder.Children.Clear();
                renderer.WriteBlock(new Decorator { Child = table });
            }
        }
    }
}
