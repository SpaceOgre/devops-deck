using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A multi-line box for code (Settings › Team profile's JSON view): monospace text in the app's own <see cref="TextBox"/>, a
/// line number column beside it on the same lines (<c>Size.Code.Line</c>), and one line that can be marked as wrong
/// (<see cref="ErrorLine"/>: its number in <c>Status.Failed</c> on its tinted band). Both scroll together, sideways too
/// (no wrapping). <see cref="CaretLine"/> puts the caret at a line's start and gives the box the focus.
/// </summary>
[Avalonia.Controls.Metadata.TemplatePart("PART_Text", typeof(TextBox))]
[Avalonia.Controls.Metadata.TemplatePart("PART_Scroll", typeof(ScrollViewer))]
public class CodeBox : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<CodeBox, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<int?> ErrorLineProperty =
        AvaloniaProperty.Register<CodeBox, int?>(nameof(ErrorLine));

    public static readonly StyledProperty<int?> CaretLineProperty =
        AvaloniaProperty.Register<CodeBox, int?>(nameof(CaretLine));

    public static readonly StyledProperty<double> LineHeightProperty =
        AvaloniaProperty.Register<CodeBox, double>(nameof(LineHeight), 18);

    public static readonly DirectProperty<CodeBox, string> LineNumbersProperty =
        AvaloniaProperty.RegisterDirect<CodeBox, string>(nameof(LineNumbers), o => o.LineNumbers);

    public static readonly DirectProperty<CodeBox, Thickness> ErrorMarkProperty =
        AvaloniaProperty.RegisterDirect<CodeBox, Thickness>(nameof(ErrorMark), o => o.ErrorMark);

    public static readonly DirectProperty<CodeBox, bool> HasErrorLineProperty =
        AvaloniaProperty.RegisterDirect<CodeBox, bool>(nameof(HasErrorLine), o => o.HasErrorLine);

    public static readonly DirectProperty<CodeBox, string> ErrorLineTextProperty =
        AvaloniaProperty.RegisterDirect<CodeBox, string>(nameof(ErrorLineText), o => o.ErrorLineText);

    private string _errorLineText = string.Empty;
    private string _lineNumbers = "1";
    private Thickness _errorMark;
    private bool _hasErrorLine;
    private TextBox? _text;
    private ScrollViewer? _scroll;

    /// <summary>The code; two-way.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The 1-based line to mark as wrong, or null.</summary>
    public int? ErrorLine
    {
        get => GetValue(ErrorLineProperty);
        set => SetValue(ErrorLineProperty, value);
    }

    /// <summary>A 1-based line to put the caret on (its start); set it again to move there again.</summary>
    public int? CaretLine
    {
        get => GetValue(CaretLineProperty);
        set => SetValue(CaretLineProperty, value);
    }

    /// <summary>A line's height, for the text and the numbers alike (<c>Size.Code.Line</c>).</summary>
    public double LineHeight
    {
        get => GetValue(LineHeightProperty);
        set => SetValue(LineHeightProperty, value);
    }

    /// <summary>The numbers, one per line of <see cref="Text"/>.</summary>
    public string LineNumbers
    {
        get => _lineNumbers;
        private set => SetAndRaise(LineNumbersProperty, ref _lineNumbers, value);
    }

    /// <summary>Where the error line's band starts (its top margin), from the top of the numbers.</summary>
    public Thickness ErrorMark
    {
        get => _errorMark;
        private set => SetAndRaise(ErrorMarkProperty, ref _errorMark, value);
    }

    /// <summary>The marked line's number as text, drawn over its band.</summary>
    public string ErrorLineText
    {
        get => _errorLineText;
        private set => SetAndRaise(ErrorLineTextProperty, ref _errorLineText, value);
    }

    /// <summary>Whether a line is marked (and exists).</summary>
    public bool HasErrorLine
    {
        get => _hasErrorLine;
        private set => SetAndRaise(HasErrorLineProperty, ref _hasErrorLine, value);
    }

    /// <summary>How many lines <paramref name="text"/> has (an empty text has one).</summary>
    public static int CountLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 1;
        }

        var lines = 1;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    /// <summary>Where line <paramref name="line"/> (1-based) starts in <paramref name="text"/>; past the end, the end.</summary>
    public static int LineStart(string? text, int line)
    {
        if (string.IsNullOrEmpty(text) || line <= 1)
        {
            return 0;
        }

        var seen = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' && ++seen == line)
            {
                return i + 1;
            }
        }

        return text.Length;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _text = e.NameScope.Find<TextBox>("PART_Text");
        _scroll = e.NameScope.Find<ScrollViewer>("PART_Scroll");
        Update();
        MoveCaret();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == ErrorLineProperty || change.Property == LineHeightProperty)
        {
            Update();
        }
        else if (change.Property == CaretLineProperty)
        {
            MoveCaret();
        }
    }

    private void Update()
    {
        var count = CountLines(Text);
        if (CountLines(LineNumbers) != count || LineNumbers.Length == 0)
        {
            var numbers = new StringBuilder();
            for (var i = 1; i <= count; i++)
            {
                if (i > 1)
                {
                    numbers.Append('\n');
                }

                numbers.Append(i.ToString(CultureInfo.InvariantCulture));
            }

            LineNumbers = numbers.ToString();
        }

        HasErrorLine = ErrorLine is { } line && line >= 1 && line <= count;
        ErrorMark = HasErrorLine ? new Thickness(0, (ErrorLine!.Value - 1) * LineHeight, 0, 0) : default;
        ErrorLineText = HasErrorLine ? ErrorLine!.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
    }

    private void MoveCaret()
    {
        if (_text is null || CaretLine is not { } line)
        {
            return;
        }

        _text.CaretIndex = LineStart(_text.Text, line);
        _text.Focus();
        if (_scroll is { } scroll)
        {
            // The text box is as tall as its text, so the frame's own scroll viewer brings the line into view: a few
            // lines above it stay visible for context.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                var top = (line - 1) * LineHeight;
                if (top < scroll.Offset.Y || top + LineHeight > scroll.Offset.Y + scroll.Viewport.Height)
                {
                    scroll.Offset = new Vector(scroll.Offset.X, Math.Max(0, top - (ContextLines * LineHeight)));
                }
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    // Lines shown above the caret's line when the box scrolls to it.
    private const int ContextLines = 3;
}
