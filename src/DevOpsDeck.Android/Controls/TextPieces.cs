using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone.Reading;
using MarkView.Avalonia;
using MarkView.Avalonia.Rendering;
using MarkView.Avalonia.Rendering.Inlines;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>A piece of a text and what draws it: words, or one thing that is selected as a whole.</summary>
internal sealed record ShownPiece(Control Control, TextPiece Piece)
{
    internal TextBlock? Words => Control as TextBlock;
}

/// <summary>
/// The pieces of a text on the screen, in the order they are read: MarkView 12.5.0 keeps its own list to itself. What is copied of
/// them is what its "Select all" copies, and the wide tables of a wiki page as well, which it does not find.
/// <c>TextPiecesTests</c> compares the two, also after an upgrade.
/// </summary>
internal static class TextPieces
{
    /// <summary>The blocks of a Markdown text, or null when it is not drawn as one.</summary>
    internal static Avalonia.Controls.Controls? Blocks(Control text) =>
        text is MarkdownView { IsRendered: true } && Viewer(text) is { Content: Grid { Children: [Panel blocks, ..] } } ? blocks.Children : null;

    internal static MarkdownViewer? Viewer(Control text) => text.GetVisualDescendants().OfType<MarkdownViewer>().FirstOrDefault();

    internal static IReadOnlyList<ShownPiece> Of(Control text)
    {
        List<ShownPiece> pieces = [];
        if (text is TextBlock words)
        {
            pieces.Add(OfWords(words));
        }
        else if (Blocks(text) is { } blocks)
        {
            TextBlock? mark = null;
            foreach (var block in blocks)
            {
                Add(pieces, block, ref mark);
            }
        }
        else if (text.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)) is { } plain)
        {
            // It could not be drawn as Markdown: it is one plain text, with a note under it.
            pieces.Add(OfWords(plain));
        }

        return pieces;
    }

    // The mark of a list's item goes before the first piece of it.
    private static void Add(List<ShownPiece> pieces, Control block, ref TextBlock? mark)
    {
        if (!block.IsVisible)
        {
            return;
        }

        switch (block)
        {
            case not null when MarkdownSelection.GetCopyText(block) is { } written:
                AddOne(pieces, new(block, new(TextPiece.Drawn.ToString(), "\n", new Dictionary<int, string> { [0] = written })), ref mark);
                break;
            case MarkdownSelectableTextBlock words:
                AddOne(pieces, OfWords(words), ref mark);
                break;
            case Border code when code.Classes.Contains("markdown-code-block"):
                if (Code(code.Child) is { } lines)
                {
                    AddOne(pieces, OfWords(lines), ref mark);
                }

                break;
            case Panel list when list.Classes.Contains("markdown-list"):
                foreach (var item in list.Children.OfType<Grid>())
                {
                    AddItem(pieces, item);
                }

                break;
            case Grid table when table.Classes.Contains("markdown-table"):
                AddTable(pieces, table, ref mark);
                break;
            case Panel panel:
                foreach (var child in panel.Children)
                {
                    Add(pieces, child, ref mark);
                }

                break;
            case Decorator { Child: { } child }:
                Add(pieces, child, ref mark);
                break;
        }
    }

    private static void AddOne(List<ShownPiece> pieces, ShownPiece piece, ref TextBlock? mark)
    {
        if (mark is not null)
        {
            pieces.Add(new(mark, new(mark.Text!, " ")));
            mark = null;
        }

        pieces.Add(piece);
    }

    private static void AddItem(List<ShownPiece> pieces, Grid item)
    {
        var first = item.Children.FirstOrDefault(c => Grid.GetColumn(c) == 0);
        var mark = first as TextBlock ?? (first as ContentControl)?.Content as TextBlock;
        if (string.IsNullOrEmpty(mark?.Text))
        {
            mark = null;
        }

        foreach (var content in item.Children.OfType<Panel>().Where(c => Grid.GetColumn(c) == 1))
        {
            Add(pieces, content, ref mark);
        }
    }

    // A cell's texts have a space between them, cells a tab and rows a line's end.
    private static void AddTable(List<ShownPiece> pieces, Grid table, ref TextBlock? mark)
    {
        var cells = table.Children.OfType<Border>().ToList();
        for (var i = 0; i < cells.Count; i++)
        {
            var all = cells[i].GetSelfAndLogicalTexts().Select(OfWords).ToList();
            var texts = all.Where(t => t.Piece.Text.Length > 0).ToList();
            if (texts.Count == 0)
            {
                texts = [.. all.Take(1)];
            }

            var after = i == cells.Count - 1 || Grid.GetRow(cells[i + 1]) != Grid.GetRow(cells[i]) ? "\n" : "\t";
            for (var t = 0; t < texts.Count; t++)
            {
                AddOne(pieces, texts[t] with { Piece = texts[t].Piece with { After = t == texts.Count - 1 ? after : " " } }, ref mark);
            }
        }
    }

    private static IEnumerable<MarkdownSelectableTextBlock> GetSelfAndLogicalTexts(this Control control) => control switch
    {
        MarkdownSelectableTextBlock words => [words],
        Panel panel => panel.Children.SelectMany(GetSelfAndLogicalTexts),
        Decorator { Child: { } child } => child.GetSelfAndLogicalTexts(),
        _ => [],
    };

    // Code is behind what scrolls it, and beside its line numbers.
    private static TextBlock? Code(object? content) => content switch
    {
        TextBlock code => code,
        ScrollViewer scroll => Code(scroll.Content),
        Decorator inside => Code(inside.Child),
        Grid { Children: [TextBlock, TextBlock code] } => code,
        _ => null,
    };

    private static ShownPiece OfWords(TextBlock words)
    {
        if (words.Inlines is not { Count: > 0 } inlines)
        {
            return new(words, new(words.Text ?? string.Empty, "\n"));
        }

        var text = new StringBuilder();
        var written = new Dictionary<int, string>();
        var links = new List<TextLink>();
        Read(inlines, text, written, links);
        return new(words, new(text.ToString(), "\n", written.Count == 0 ? null : written, links.Count == 0 ? null : links));
    }

    private static void Read(InlineCollection inlines, StringBuilder text, Dictionary<int, string> written, List<TextLink> links)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    text.Append(run.Text);
                    break;
                case LineBreak:
                    text.Append(Environment.NewLine);
                    break;
                case Span span:
                    var start = text.Length;
                    Read(span.Inlines, text, written, links);
                    if (span is MarkdownHyperlink { NavigateUri: { } to } && MarkdownLinks.ToWeb(to.OriginalString) is { } address)
                    {
                        links.Add(new(new(start, text.Length), address.AbsoluteUri));
                    }

                    break;
                case InlineUIContainer { Child: var child }:
                    written[text.Length] = (child is null ? null : MarkdownSelection.GetCopyText(child)) ?? string.Empty;
                    text.Append(TextPiece.Drawn);
                    break;
            }
        }
    }
}
