using Avalonia;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The text of a box that holds hundreds of lines. Avalonia's own presenter shapes the whole text again for each letter;
/// this one keeps the shaped lines above the line that changed. Look at it at each Avalonia upgrade: it uses
/// <see cref="TextRunCache"/>, a preview API, and does what <see cref="TextPresenter"/>'s private layout does. If one of them
/// breaks it, put <c>TextPresenter</c> back in the <c>LongTextBox</c> theme and delete this class: the box stays right and
/// becomes slower. <c>LongTextPresenterTests</c> compares the two.
/// </summary>
public sealed class LongTextPresenter : TextPresenter
{
    // Widths that differ by less are the same, as near enough as the base takes them.
    private const double Close = 1e-9;

    private TextRunCache? _shaped;
    private string _text = string.Empty;
    private Looks? _looks;
    private Size _constraint;

    protected override Type StyleKeyOverride => typeof(TextPresenter);

    protected override Size MeasureOverride(Size availableSize)
    {
        _constraint = availableSize;
        return base.MeasureOverride(availableSize);
    }

    // As the base does: the width it was given, when that is another than the one it was measured with.
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (!(Math.Abs(_constraint.Width - finalSize.Width) < Close))
        {
            _constraint = new Size(Math.Ceiling(finalSize.Width), double.PositiveInfinity);
        }

        return base.ArrangeOverride(finalSize);
    }

    protected override TextLayout CreateTextLayout()
    {
        // A character being composed, a colour for selected text and a password are parts with looks of their own.
        if (!string.IsNullOrEmpty(PreeditText) || SelectionForegroundBrush is not null || PasswordChar != default)
        {
            return base.CreateTextLayout();
        }

        var text = Text ?? string.Empty;
        var looks = new Looks(new Typeface(FontFamily, FontStyle, FontWeight, FontStretch, FontVariations), FontSize, Foreground, LetterSpacing, FlowDirection, FontFeatures);
        _shaped ??= new TextRunCache();
        if (looks != _looks)
        {
            _shaped.Invalidate();
        }
        else if (!ReferenceEquals(text, _text))
        {
            _shaped.InvalidateFrom(FirstChangedLine(_text, text));
        }

        (_text, _looks) = (text, looks);
        return new TextLayout(
            text,
            looks.Typeface,
            FontSize,
            Foreground,
            TextAlignment,
            TextWrapping,
            flowDirection: FlowDirection,
            maxWidth: OrEndless(_constraint.Width),
            maxHeight: OrEndless(_constraint.Height),
            lineHeight: LineHeight,
            letterSpacing: LetterSpacing,
            fontFeatures: FontFeatures,
            textRunCache: _shaped);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _shaped?.Dispose();
        (_shaped, _text, _looks) = (null, string.Empty, null);
    }

    // Where the line starts in which the two texts part. A line end written in another way than \n only makes it start earlier.
    private static int FirstChangedLine(string before, string now)
    {
        var same = before.AsSpan().CommonPrefixLength(now);
        return same == 0 ? 0 : now.LastIndexOf('\n', same - 1) + 1;
    }

    private static double OrEndless(double size) => Math.Abs(size) < Close ? double.PositiveInfinity : size;

    /// <summary>What a shaped line was made with, besides its text.</summary>
    private sealed record Looks(Typeface Typeface, double FontSize, IBrush? Foreground, double LetterSpacing, FlowDirection Direction, FontFeatureCollection? Features);
}
