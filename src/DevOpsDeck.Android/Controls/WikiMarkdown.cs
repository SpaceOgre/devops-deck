using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone.Wiki;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;
using MarkView.Avalonia.SyntaxHighlighting;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>A wiki page's text: what is wider than the phone moves sideways in itself, and a diagram is its text.</summary>
internal static class WikiMarkdown
{
    /// <param name="page">The page, for its pictures, its addresses and what it mentions.</param>
    /// <param name="open">Opens a mention.</param>
    /// <param name="follow">Follows a link.</param>
    /// <param name="openInBrowser">Opens the page in the browser.</param>
    /// <param name="markdown">The text.</param>
    internal static MarkdownView Build(WikiReadPage page, ICommand open, ICommand follow, Action openInBrowser, string markdown)
    {
        var view = new MarkdownView
        {
            Images = page.Pictures,
            Addresses = page.Addresses,
            Mentions = page.Mentions,
            LinkCommand = follow,
            Own = new Blocks(new MentionLines(page.Mentions, open), openInBrowser),
            Markdown = markdown,
        };

        // As in a comment: a finger that moves scrolls, it does not select.
        view.AddHandler(InputElement.PointerMovedEvent, (_, e) => e.Handled = true, RoutingStrategies.Tunnel);
        return view;
    }

    private sealed class Blocks(IMarkViewExtension mentions, Action openInBrowser) : IMarkViewExtension
    {
        public void Register(AvaloniaRenderer renderer)
        {
            ArgumentNullException.ThrowIfNull(renderer);
            mentions.Register(renderer);
            renderer.ObjectRenderers.Insert(0, new WideTables());
            renderer.ObjectRenderers.Insert(0, new LongLines());

            // Before the code it is a kind of.
            renderer.ObjectRenderers.Insert(0, new Diagrams(openInBrowser));
        }
    }

    /// <summary>The one block that <paramref name="write"/> writes, on its own.</summary>
    private static Control? Drawn(AvaloniaRenderer renderer, Action write)
    {
        var holder = new StackPanel();
        renderer.Push(holder);
        write();
        renderer.Pop();
        var drawn = holder.Children.FirstOrDefault();
        holder.Children.Clear();
        return drawn;
    }

    private sealed class WideTables : AvaloniaObjectRenderer<Table>
    {
        // In characters. A column of words is at least this wide, one long word makes it wider, and none is wider than a phone.
        private const int Words = 12;
        private const int Least = 5;
        private const int Most = 24;

        private readonly WeightedTableRenderer _inner = new();

        protected override void Write(AvaloniaRenderer renderer, Table obj)
        {
            if (Drawn(renderer, () => _inner.Write(renderer, obj)) is not Grid table)
            {
                return;
            }

            var least = new int[table.ColumnDefinitions.Count];
            foreach (var row in obj.OfType<TableRow>())
            {
                var column = 0;
                foreach (var cell in row.OfType<TableCell>())
                {
                    if (cell.ColumnSpan == 1 && column < least.Length)
                    {
                        least[column] = Math.Max(least[column], LeastOf(cell));
                    }

                    column += cell.ColumnSpan;
                }
            }

            var character = Ui.BaseWidth(new string('n', 10)) / 10;
            for (var i = 0; i < least.Length; i++)
            {
                table.ColumnDefinitions[i].MinWidth = (Math.Clamp(least[i], Least, Most) * character) + (2 * Sizes.Gap);
            }

            renderer.WriteBlock(new WideBlock(table, table.ColumnDefinitions.Sum(c => c.MinWidth)));
        }

        private static int LeastOf(TableCell cell)
        {
            var text = string.Concat(cell.Descendants<LeafInline>().Select(i => i switch
            {
                LiteralInline literal => literal.Content.ToString(),
                CodeInline code => code.Content,
                LineBreakInline => " ",
                _ => string.Empty,
            }));
            return Math.Max(Math.Min(text.Length, Words), text.Split(' ').Max(word => word.Length));
        }
    }

    /// <summary>Code as it is written, its lines whole.</summary>
    private sealed class LongLines : AvaloniaObjectRenderer<CodeBlock>
    {
        private readonly TextMateCodeBlockRenderer _inner = new();

        protected override void Write(AvaloniaRenderer renderer, CodeBlock obj)
        {
            var wraps = renderer.WrapCodeBlockLines;
            renderer.WrapCodeBlockLines = false;
            var drawn = Drawn(renderer, () => _inner.Write(renderer, obj));
            renderer.WrapCodeBlockLines = wraps;
            if (drawn is null)
            {
                return;
            }

            // The bar over it, with its language and the button that copies it, stays where it is.
            if (drawn.GetSelfAndLogicalDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("markdown-code-block")) is { Child: { } lines } box)
            {
                box.Child = null;
                box.Child = new WideBlock(lines, null);
            }

            renderer.WriteBlock(drawn);
        }
    }

    private sealed class Diagrams(Action openInBrowser) : AvaloniaObjectRenderer<DiagramBlock>
    {
        protected override void Write(AvaloniaRenderer renderer, DiagramBlock obj)
        {
            var name = Ui.Text("Diagram", bold: true);
            var written = Ui.Text(obj.Written, TextSize.Small, "Text.Secondary", wrap: false).Token(TextBlock.FontFamilyProperty, "Font.Mono");
            written.TextTrimming = TextTrimming.None;
            var open = Ui.Secondary("Open in browser", openInBrowser, icon: "Icon.External");
            open.HorizontalAlignment = HorizontalAlignment.Stretch;
            var card = new Border
            {
                Child = Ui.Column(Sizes.Gap, name, Ui.Small("It is shown as its text. The browser draws it."), new WideBlock(written, null), open),
                Padding = new Thickness(Sizes.IconGap),
                CornerRadius = new CornerRadius(Sizes.Radius),
                BorderThickness = new Thickness(1),
            }.Token(Border.BackgroundProperty, "Surface.Raised").Token(Border.BorderBrushProperty, "Border.Default");
            renderer.WriteBlock(card);
        }
    }
}

/// <summary>
/// A block that may be wider than the screen: it is as wide as there is room, and a finger moves what is in it sideways.
/// The page around it never moves so.
/// </summary>
internal sealed class WideBlock : Decorator
{
    private readonly SideScroll _side = new();
    private readonly double? _least;

    /// <param name="content">What is in it.</param>
    /// <param name="least">The least width it can be read at; null: as wide as it is.</param>
    internal WideBlock(Control content, double? least)
    {
        _least = least;
        Child = content;
        ClipToBounds = true;
        SideDrag.Attach(this, _side);
        _side.Changed += InvalidateArrange;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = _least is { } least ? Math.Max(least, availableSize.Width) : double.PositiveInfinity;
        Child!.Measure(new Size(width, double.PositiveInfinity));
        return new Size(Math.Min(Child.DesiredSize.Width, availableSize.Width), Child.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Max(finalSize.Width, _least ?? Child!.DesiredSize.Width);
        if (_side.Max != width - finalSize.Width)
        {
            _side.SetMax(width - finalSize.Width);
        }

        Child!.Arrange(new Rect(-_side.Offset, 0, width, finalSize.Height));
        return finalSize;
    }
}
