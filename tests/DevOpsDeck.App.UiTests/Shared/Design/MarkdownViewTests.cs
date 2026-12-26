using System.Reflection;
using System.Windows.Input;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// <see cref="MarkdownView"/> in a real (headless) visual tree: what MarkView actually renders from raw HTML, what a
/// click on each kind of link does, and the plain-text fallback.
/// </summary>
public class MarkdownViewTests
{
    private const string Links = """
        [web](https://example.com/docs) <https://example.com/auto> [plain http](http://example.com/old)
        [script](javascript:alert(1)) [file](file:///C:/Temp/a.txt) [mail](mailto:a@example.com)
        [settings](ms-settings:privacy) [relative](docs/readme.md) [anchor](#top) and #123 and !4821
        """;

    // MarkView keeps a same-document anchor (#top) as a link of its own: it scrolls to the heading and never reaches
    // the transform or the command.
    private static readonly string[] _linkNames = ["web", "https://example.com/auto", "plain http", "anchor"];
    private static readonly string[] _clicked = ["https://example.com/docs", "https://example.com/auto", "http://example.com/old"];
    private static readonly string[] _asked = ["https://example.com/a.png"];
    private static readonly string[] _definedLink = ["the docs"];
    private static readonly string[] _chips = ["#4102", "!4817"];

    [Test]
    public async Task Raw_html_shows_as_text_and_comments_are_left_out()
    {
        var text = await HeadlessApp.RunAsync(async () =>
        {
            var (window, viewer) = await ShowAsync(new MarkdownView
            {
                Markdown = "Before <u>not underlined</u> <b class=\"x\">not bold</b> <script>alert('x')</script>\n\n<div onclick=\"run()\">block</div>\n\n<!-- hidden note -->\n\n<img src=\"https://example.com/a.png\">",
            });
            viewer.SelectAll();
            var selected = viewer.SelectedText;
            window.Close();
            return selected;
        });

        await Assert.That(text).Contains("<u>not underlined</u>");
        await Assert.That(text).Contains("<b class=\"x\">not bold</b>");
        await Assert.That(text).Contains("<script>alert('x')</script>");
        await Assert.That(text).Contains("<div onclick=\"run()\">block</div>");
        await Assert.That(text).Contains("<img src=\"https://example.com/a.png\">");
        await Assert.That(text).DoesNotContain("hidden note");
    }

    [Test]
    public async Task Only_http_links_are_links_and_a_click_only_runs_the_command()
    {
        var (clicked, linkNames, launchable) = await HeadlessApp.RunAsync(async () =>
        {
            var command = new RecordingCommand();
            var (window, viewer) = await ShowAsync(new MarkdownView { Markdown = Links, LinkCommand = command });
            var links = TextLinks.In(viewer);
            foreach (var link in links)
            {
                link.GetProvider<IInvokeProvider>()!.Invoke();
            }

            Dispatcher.UIThread.RunJobs();
            var names = links.Select(l => l.GetName()).ToList();
            window.Close();
            return (command.Executed, names, MarkdownViewerDefaults.LaunchableLinkSchemes.Count);
        });

        await Assert.That(linkNames).IsEquivalentTo(_linkNames);
        await Assert.That(clicked.Select(u => u.AbsoluteUri))
            .IsEquivalentTo(_clicked);
        await Assert.That(launchable).IsEqualTo(0);
    }

    [Test]
    public async Task A_text_the_renderer_cannot_take_falls_back_to_plain_text_with_a_note()
    {
        var (isFallback, plain, note) = await HeadlessApp.RunAsync(async () =>
        {
            var view = new MarkdownView
            {
                Markdown = "# Title\n\n**bold**",
                Prepare = _ => throw new InvalidOperationException("The renderer failed."),
            };
            var (window, _) = await ShowAsync(view);
            var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            window.Close();
            return (view.IsFallback, texts.Contains("# Title\n\n**bold**"), texts.Contains(MarkdownView.FallbackNote));
        });

        await Assert.That(isFallback).IsTrue();
        await Assert.That(plain).IsTrue();
        await Assert.That(note).IsTrue();
    }

    [Test]
    public async Task Images_go_through_the_loader_only_for_http_addresses()
    {
        var asked = await HeadlessApp.RunAsync(async () =>
        {
            var images = new RecordingImages();
            var (window, _) = await ShowAsync(new MarkdownView
            {
                Markdown = "![a](https://example.com/a.png =300x)\n\n![b](file:///C:/Windows/b.png)\n\n![c](data:image/png;base64,iVBORw0KGgo=)\n\n![d](relative/d.png)",
                Images = images,
            });
            await MarkdownImageLoads.WhenIdleAsync();
            Dispatcher.UIThread.RunJobs();
            window.Close();
            return images.Asked;
        });

        await Assert.That(asked.Select(u => u.AbsoluteUri)).IsEquivalentTo(_asked);
    }

    [Test]
    public async Task A_picture_with_frames_is_shown_still()
    {
        var shown = await HeadlessApp.RunAsync(async () =>
        {
            var (window, viewer) = await ShowAsync(new MarkdownView { Markdown = "![two](https://example.com/two.gif)", Images = new TwoFrames() });
            Image? Picture() => viewer.GetVisualDescendants().OfType<Image>().FirstOrDefault(i => i.Source is not null);
            await Layouts.UntilAsync(view: viewer, condition: () => Picture() is not null);

            // MarkView's player is not public: ask it whether it plays. A version that names these otherwise fails here.
            var player = Picture()!.Source!;
            object? Of(string name) => player.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(player);
            var state = (Of("ShouldPlay"), Of("HoldsFrames"), Of("FrameIndex"));
            window.Close();
            return state;
        });

        await Assert.That(shown).IsEqualTo(((object?)false, (object?)false, (object?)0));
    }

    // Since Markdig 1.8 a link's definition is a block where it was written: it is shown as nothing, as before.
    [Test]
    public async Task A_link_definition_shows_nothing_and_its_link_leads_there()
    {
        var (shown, links) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, viewer) = await ShowAsync(new MarkdownView { Markdown = "[docs]: https://example.com/docs \"Docs\"\n\nSee [the docs][docs].\n\n[other]: https://example.com/other" });
            var text = string.Join('|', viewer.GetVisualDescendants().OfType<TextBlock>().Select(Text));
            var names = TextLinks.In(viewer).Select(l => l.GetName()).ToList();
            window.Close();
            return (text, names);
        });

        await Assert.That(shown).IsEqualTo("See the docs.");
        await Assert.That(links).IsEquivalentTo(_definedLink);

        static string Text(TextBlock block) => block.Inlines is { Count: > 0 } inlines ? string.Concat(inlines.Select(Of)) : block.Text ?? string.Empty;

        static string Of(Inline inline) => inline switch
        {
            Run run => run.Text ?? string.Empty,
            Span span => string.Concat(span.Inlines.Select(Of)),
            _ => string.Empty,
        };
    }

    [Test]
    public async Task A_details_section_starts_closed_and_opens_on_a_click()
    {
        var (summary, closedVisible, openVisible, openAtStart, copied) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, _) = await ShowAsync(new MarkdownView
            {
                Markdown = "Intro\n\n<details> <summary> Coverage </summary>\n\n| File | Lines |\n|---|---|\n| a.cs | 1/1 |\n\n</details>\n\n<details open>\n\nShown\n\n</details>",
            });
            var sections = window.GetVisualDescendants().OfType<MarkdownDetails>().ToList();
            var first = sections[0];
            window.UpdateLayout();
            var closed = first.IsExpanded || first.Body.Bounds.Height > 0;
            first.Toggle();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var open = first.IsExpanded && first.Body.IsEffectivelyVisible && first.Body.Bounds.Height > 0;
            var viewer = window.GetVisualDescendants().OfType<MarkdownViewer>().Single();
            viewer.SelectAll();
            var selected = viewer.SelectedText;
            var result = (first.Summary, closed, open, sections[1].IsExpanded, selected);
            window.Close();
            return result;
        });

        await Assert.That(summary).IsEqualTo("Coverage");
        await Assert.That(closedVisible).IsFalse();
        await Assert.That(openVisible).IsTrue();
        await Assert.That(openAtStart).IsTrue();

        // The section's summary and its blocks are selectable with the rest of the text.
        await Assert.That(copied).Contains("Intro");
        await Assert.That(copied).Contains("Coverage");
        await Assert.That(copied).Contains("a.cs");
        await Assert.That(copied).Contains("Shown");
    }

    [Test]
    public async Task A_details_summary_styles_raw_code_and_copies_its_literal_text()
    {
        const string label = "Sample.Library 1.0 → 1.1 <code>escaped</code> <kbd>key</kbd> <code class=\"x\">tag</code> <code>unclosed";
        const string literalCode = "#4102 ![image](https://example.com/a.png =30x20) <img> <!-- keep --> &lt;T&gt;";
        var (name, displayed, styled, copied) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, viewer) = await ShowAsync(new MarkdownView
            {
                Markdown = """
                    <details>
                    <summary><CoDe>Sample.Library</cOdE> 1.0 → 1.1 &lt;code&gt;escaped&lt;/code&gt; <kbd>key</kbd> <code class="x">tag</code> <code>unclosed</summary>

                    Ordinary **release notes**.

                    </details>

                    <details> <summary> <code>#4102 ![image](https://example.com/a.png =30x20) <img> <!-- keep --> &amp;lt;T&amp;gt;</code> </summary>
                    </details>

                    Body reference: `Sample.Library`.
                    """,
            });
            var sections = window.GetVisualDescendants().OfType<MarkdownDetails>().ToList();
            var header = sections[0].GetVisualDescendants().OfType<Button>().Single();
            var text = header.GetVisualDescendants().OfType<TextBlock>().Single();
            var runs = text.Inlines!.OfType<Run>().ToList();
            var code = runs.FirstOrDefault();
            var reference = viewer.GetVisualDescendants().OfType<TextBlock>()
                .SelectMany(t => t.Inlines?.OfType<Run>() ?? [])
                .First(r => r.Text == "Sample.Library" && r != code);
            viewer.SelectAll();
            var result = (
                ControlAutomationPeer.CreatePeerForElement(header)!.GetName(),
                string.Concat(runs.Select(r => r.Text)),
                code?.Text == "Sample.Library" && code.FontFamily == reference.FontFamily
                    && code.Background is not null && Equals(code.Background, reference.Background)
                    && runs.Last().Background is null,
                viewer.SelectedText);
            window.Close();
            return result;
        });

        await Assert.That(name).IsEqualTo(label);
        await Assert.That(displayed).IsEqualTo(label);
        await Assert.That(styled).IsTrue();
        await Assert.That(copied).Contains(label);
        await Assert.That(copied).Contains(literalCode);
    }

    [Test]
    public async Task Known_mentions_are_chips_that_run_the_command_and_others_stay_text()
    {
        var mentions = new StubMentions();
        var command = new MentionCommand();
        var (chipsBefore, chips, clicked, text) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, viewer) = await ShowAsync(new MarkdownView
            {
                Markdown = "Resolved: #4102\nSee !4817 and #4199, not `#4102`.",
                Mentions = mentions,
                MentionCommand = command,
            });
            var before = window.GetVisualDescendants().OfType<MentionChip>().Count();

            // The resolver learns the ids after the first render (as the pane's loads do): the view renders again.
            mentions.Known.Add(new MarkdownMention(MentionKind.WorkItem, 4102, "Write the CSV writer", "Icon.Task", null, "Active", null, StatusKind.Running));
            mentions.Known.Add(new MarkdownMention(MentionKind.PullRequest, 4817, "Totals in decimal", "Icon.PullRequest", null, "Active", null, StatusKind.Running));
            mentions.Raise();
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();

            var found = window.GetVisualDescendants().OfType<MentionChip>().ToList();
            found[0].Command!.Execute(found[0].CommandParameter);
            viewer.SelectAll();
            var selected = viewer.SelectedText;
            window.Close();
            return (before, found.Select(c => c.Mention!.Written).ToList(), command.Executed, selected);
        });

        await Assert.That(chipsBefore).IsEqualTo(0);
        await Assert.That(chips).IsEquivalentTo(_chips, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(clicked.OfType<MarkdownMention>().Single().Id).IsEqualTo(4102);
        await Assert.That(text).Contains("Resolved: #4102");
        await Assert.That(text).Contains("See !4817 and");
        await Assert.That(text).Contains("#4199");
        await Assert.That(text).Contains("not #4102");
    }

    [Test]
    public async Task Person_mentions_show_the_person_or_unknown_user_never_the_raw_id_and_copy_as_the_name()
    {
        var robin = Guid.Parse("0a11e700-0000-4000-8000-000000000002");
        var me = Guid.Parse("0a11e700-0000-4000-8000-000000000001");
        var mentions = new StubMentions();
        var (before, shown, text, lines) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, viewer) = await ShowAsync(new MarkdownView
            {
                Markdown = "Ask @<0A11E700-0000-4000-8000-000000000002> and @<0a11e700-0000-4000-8000-000000000001>; "
                    + "@<0A11E700-0000-4000-8000-0000000009FF> left. `@<0A11E700-0000-4000-8000-000000000002>`",
                Mentions = mentions,
            });
            var first = window.GetVisualDescendants().OfType<PersonMention>().Select(p => p.Text).ToList();

            // Learnt after the first render (the threads' identities come with the threads): the view renders again.
            mentions.People.Add(new MarkdownPerson(robin, new DevOpsDeck.App.Shared.People.PersonKey(robin.ToString("D"), "Robin Sample", Descriptor: "aad.cm9iaW4")));
            mentions.People.Add(new MarkdownPerson(me, new DevOpsDeck.App.Shared.People.PersonKey(me.ToString("D"), "Alex Example"), IsMe: true));
            mentions.Raise();
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();

            var found = window.GetVisualDescendants().OfType<PersonMention>()
                .Select(p => (p.Text, Tip: ToolTip.GetTip(p) as string, Me: p.Classes.Contains(":me"),
                    Avatar: p.GetVisualDescendants().OfType<Avatar>().Any(a => a.IsEffectivelyVisible), Focusable: p.Focusable))
                .ToList();
            // What the line draws: its runs (a chip's copy text is not drawn).
            var texts = window.GetVisualDescendants().OfType<TextBlock>()
                .SelectMany(t => t.Inlines ?? [])
                .OfType<Avalonia.Controls.Documents.Run>()
                .Select(r => r.Text ?? string.Empty)
                .ToList();
            viewer.SelectAll();
            var selected = viewer.SelectedText;
            window.Close();
            return (first, found, selected, texts);
        });

        // Before anything is known each is "@unknown user"; the one in code is code.
        await Assert.That(before).IsEquivalentTo(new[] { PersonMention.UnknownText, PersonMention.UnknownText, PersonMention.UnknownText });
        await Assert.That(shown.Select(p => p.Text)).IsEquivalentTo(
            new[] { "@Robin Sample", "@Alex Example", PersonMention.UnknownText }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(shown[0].Tip).IsEqualTo("Robin Sample");
        // No picture in a mention, with or without a descriptor: the card has it large.
        await Assert.That(shown[0].Avatar).IsFalse();
        await Assert.That(shown[1].Tip).IsEqualTo("Alex Example (you)");
        await Assert.That(shown[1].Me).IsTrue();
        await Assert.That(shown[1].Avatar).IsFalse();
        await Assert.That(shown.All(p => p.Focusable)).IsTrue();
        await Assert.That(shown[2].Tip).IsEqualTo("Unknown user 0A11E700-0000-4000-8000-0000000009FF");
        await Assert.That(lines.Any(l => l.Contains("@<0A11E700-0000-4000-8000-0000000009FF>", StringComparison.OrdinalIgnoreCase))).IsFalse();
        await Assert.That(text).Contains("Ask @Robin Sample and @Alex Example;");
        await Assert.That(text).Contains("@<0A11E700-0000-4000-8000-0000000009FF> left.");
        await Assert.That(text).Contains("@<0A11E700-0000-4000-8000-000000000002>");
    }

    [Test]
    public async Task Inline_tags_render_as_formatting_and_copy_as_their_text()
    {
        var (runs, text) = await HeadlessApp.RunAsync(async () =>
        {
            var (window, viewer) = await ShowAsync(new MarkdownView
            {
                Markdown = "<code>pkg-alpha</code> 4.0.2 → 5.0.0: <b>major</b>, <i>see</i> <s>old</s><br>next line",
            });
            var found = window.GetVisualDescendants().OfType<TextBlock>()
                .SelectMany(t => t.Inlines is { } inlines ? Flatten(inlines) : [])
                .OfType<Avalonia.Controls.Documents.Run>()
                .Select(r => (r.Text, r.FontWeight, r.FontStyle, Struck: Decorated(r)))
                .ToList();
            viewer.SelectAll();
            var selected = viewer.SelectedText;
            window.Close();
            return (found, selected);
        });

        await Assert.That(runs.Exists(r => r.Text == "major" && r.FontWeight >= Avalonia.Media.FontWeight.Bold)).IsTrue();
        await Assert.That(runs.Exists(r => r.Text == "see" && r.FontStyle == Avalonia.Media.FontStyle.Italic)).IsTrue();
        await Assert.That(runs.Exists(r => r.Text == "old" && r.Struck)).IsTrue();
        await Assert.That(text).Contains("pkg-alpha 4.0.2");
        await Assert.That(text).Contains("next line");
        await Assert.That(text).DoesNotContain("<");

        static IEnumerable<Avalonia.Controls.Documents.Inline> Flatten(IEnumerable<Avalonia.Controls.Documents.Inline> inlines) =>
            inlines.SelectMany(i => i is Avalonia.Controls.Documents.Span span ? Flatten(span.Inlines).Prepend(i) : [i]);

        static bool Decorated(Avalonia.Controls.Documents.Inline inline)
        {
            for (Avalonia.StyledElement? e = inline; e is Avalonia.Controls.Documents.Inline i; e = e.Parent)
            {
                if (i.TextDecorations is { Count: > 0 })
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class StubMentions : IMarkdownMentions
    {
        public List<MarkdownMention> Known { get; } = [];

        public event EventHandler? Changed;

        public MarkdownMention? Find(MentionKind kind, int id) => Known.Find(m => m.Kind == kind && m.Id == id);

        public List<MarkdownPerson> People { get; } = [];

        public MarkdownPerson? FindPerson(Guid id) => People.Find(p => p.Id == id);

        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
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

    private sealed class RecordingCommand : ICommand
    {
        public List<Uri> Executed { get; } = [];

        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => Executed.Add((Uri)parameter!);
    }

    private sealed class MentionCommand : ICommand
    {
        public List<object?> Executed { get; } = [];

        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => Executed.Add(parameter);
    }

    private sealed class TwoFrames : IMarkdownImages
    {
        // A GIF of 8 x 8 pixels: red, then blue, for ever.
        private static readonly byte[] _gif = Convert.FromBase64String(
            "R0lGODlhCAAIAIEAAP8AAAAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQABQAAACwAAAAACAAIAAAIDwABCBxIsKDBgwgTKkwYEAAh+QQBBQABACwAAAAACAAIAIEAAP8AAAAAAAAAAAAIDwABCBxIsKDBgwgTKkwYEAA7");

        public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken) => Task.FromResult<Stream>(new MemoryStream(_gif, writable: false));
    }

    private sealed class RecordingImages : IMarkdownImages
    {
        public List<Uri> Asked { get; } = [];

        public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
        {
            Asked.Add(uri);
            return Task.FromException<Stream>(new HttpRequestException("not in this test"));
        }
    }
}
