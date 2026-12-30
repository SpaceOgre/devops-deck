using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone.Wiki;
using Markdig.Syntax;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;
using MarkView.Avalonia.SyntaxHighlighting;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>A wiki page's text: what is wider than the phone moves sideways in itself, as code and tables do.</summary>
internal static class WikiMarkdown
{
    /// <param name="page">The page, for its pictures, its addresses and what it mentions.</param>
    /// <param name="open">Opens a mention.</param>
    /// <param name="follow">Follows a link.</param>
    /// <param name="markdown">The text.</param>
    internal static MarkdownView Build(WikiReadPage page, ICommand open, ICommand follow, string markdown) =>
        TextSelection.In(new MarkdownView
        {
            Images = page.Pictures,
            Addresses = page.Addresses,
            Mentions = page.Mentions,
            LinkCommand = follow,
            Own = new Blocks(new MentionLines(page.Mentions, open)),
            WebAddress = page.Address?.AbsoluteUri,
            Markdown = markdown,
        });

    private sealed class Blocks(IMarkViewExtension mentions) : IMarkViewExtension
    {
        public void Register(AvaloniaRenderer renderer)
        {
            ArgumentNullException.ThrowIfNull(renderer);
            mentions.Register(renderer);

            // After what draws diagrams: they are a kind of code.
            var diagrams = renderer.ObjectRenderers.FindIndex(r => r.Accept(renderer, typeof(DiagramBlock)));
            renderer.ObjectRenderers.Insert(diagrams + 1, new LongLines());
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
}

/// <summary>
/// A block that may be wider than the screen: it is as wide as there is room, and a finger moves what is in it sideways.
/// The page around it never moves so.
/// </summary>
internal sealed class WideBlock : Decorator
{
    private readonly SideScroll _side = new();
    private readonly Func<double, double>? _leastOf;
    private double? _least;

    /// <param name="content">What is in it.</param>
    /// <param name="least">The least width it can be read at, given the room, when it is measured; null: as wide as it is.</param>
    internal WideBlock(Control content, Func<double, double>? least)
    {
        _leastOf = least;
        Child = content;
        ClipToBounds = true;
        SideDrag.Attach(this, _side);
        _side.Changed += InvalidateArrange;
    }

    // Drawn with nothing to see: a finger that comes down on the empty part of a cell is on the block too, not only one that
    // comes down on a word or a line.
    public override void Render(DrawingContext context) => context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

    protected override Size MeasureOverride(Size availableSize)
    {
        _least = _leastOf?.Invoke(availableSize.Width);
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

/// <summary>A table of any text on the phone: its words stay whole, and a finger moves a wide one sideways.</summary>
internal static class PhoneTables
{
    internal static void Register(AvaloniaRenderer renderer) =>
        renderer.ObjectRenderers.Insert(0, new WeightedTableRenderer(table => new WideBlock(table, Least(table))));

    private static Func<double, double> Least(Grid table)
    {
        var widths = new TableWidths();
        return room => widths.Apply(table, room);
    }
}
