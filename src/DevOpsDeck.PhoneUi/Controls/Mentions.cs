using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;
using Markdig.Syntax.Inlines;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;
using MarkView.Avalonia.Rendering.Inlines;

// The linked Markdown renderers make these by name. The desktop's own bring its person card and its tool tips, which a
// phone has no use for.
namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A work item or pull request in a text (<c>#4102</c>, <c>!4817</c>), as on the desktop: its type's icon, number, title
/// and state on one line, never wider than the text. A tap opens it; a screen reader reads the whole title.
/// </summary>
public sealed class MentionChip : LinkButton
{
    public static readonly StyledProperty<MarkdownMention?> MentionProperty = AvaloniaProperty.Register<MentionChip, MarkdownMention?>(nameof(Mention));

    public MentionChip()
    {
        Background = Brushes.Transparent;
        BorderThickness = default;
        Padding = default;
        MinHeight = 0;
    }

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>From its top to the line its words stand on, once measured.</summary>
    internal double Baseline => Content is Border { Child: MentionParts parts } frame ? frame.BorderThickness.Top + frame.Padding.Top + parts.Baseline : 0;

    public MarkdownMention? Mention
    {
        get => GetValue(MentionProperty);
        set => SetValue(MentionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == MentionProperty && Mention is { } mention)
        {
            Content = new Border
            {
                Child = new MentionParts(mention),
                Padding = new Thickness(6, 1),
                CornerRadius = new CornerRadius(Sizes.SmallRadius),
                BorderThickness = new Thickness(1),
            }.Token(Border.BackgroundProperty, "Surface.Raised").Token(Border.BorderBrushProperty, "Border.Default");
            AutomationProperties.SetName(this, mention.ToolTip);
        }
    }
}

/// <summary>What is in a <see cref="MentionChip"/>. The title is cut first, and the state only when no title would be left.</summary>
internal sealed class MentionParts : Panel
{
    private const double Gap = 6;

    // The least a title is cut to while its state is whole, at the normal text size.
    private const double LeastTitle = 48;

    private readonly Control _icon;
    private readonly Control _number;
    private readonly TextBlock _title;
    private readonly Control? _state;

    internal MentionParts(MarkdownMention mention)
    {
        _icon = Ui.Icon(mention.IconKey, Sizes.SmallIcon, brush: mention.IconColour is { } c ? new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)) : null);
        _number = Ui.Text(mention.Written, TextSize.Small, "Text.Muted", wrap: false).Token(TextBlock.FontFamilyProperty, "Font.Mono");
        _title = Ui.Text(mention.Title, TextSize.Small, wrap: false);
        Children.AddRange([_icon, _number, _title]);
        if (mention.State is { Length: > 0 } state)
        {
            _state = Ui.Badge(state, mention.StateStatus, wrap: false);
            Children.Add(_state);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _icon.Measure(Size.Infinity);
        _number.Measure(Size.Infinity);
        _title.Measure(Size.Infinity);
        _state?.Measure(Size.Infinity);
        var (title, state) = Share(availableSize.Width);
        _title.Measure(new Size(title, double.PositiveInfinity));
        _state?.Measure(new Size(state, double.PositiveInfinity));
        return new Size(Before + title + Between + state, Children.Max(c => c.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        Place(_icon, _icon.DesiredSize.Width);
        Place(_number, _number.DesiredSize.Width);
        Place(_title, Math.Max(0, finalSize.Width - Before - Between - (_state?.DesiredSize.Width ?? 0)));
        if (_state is not null)
        {
            Place(_state, _state.DesiredSize.Width);
        }

        return finalSize;

        void Place(Control part, double width)
        {
            part.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + Gap;
        }
    }

    internal double Baseline => ((DesiredSize.Height - _title.DesiredSize.Height) / 2) + _title.TextLayout.Baseline;

    private double Before => _icon.DesiredSize.Width + _number.DesiredSize.Width + (2 * Gap);

    private double Between => _state is null ? 0 : Gap;

    private (double Title, double State) Share(double width) => MentionLine.Share(
        width - Before - Between, _title.DesiredSize.Width, _state?.DesiredSize.Width ?? 0, LeastTitle * PhoneType.Factor);
}

/// <summary>
/// A link and the marks right after it, in a line of a text: all of them stand on the line's own baseline. The text gives
/// this its whole width; the marks take theirs first.
/// </summary>
internal sealed class MentionWithMarks : Panel
{
    private readonly MentionChip _link;
    private readonly TextBlock _marks;

    internal MentionWithMarks(MentionChip link, string marks)
    {
        _link = link;
        _marks = new TextBlock { Text = marks };
        Children.AddRange([_link, _marks]);
    }

    private double Baseline => Math.Max(_link.Baseline, _marks.TextLayout.Baseline);

    protected override Size MeasureOverride(Size availableSize)
    {
        _marks.Measure(Size.Infinity);
        _link.Measure(availableSize.WithWidth(Math.Max(0, availableSize.Width - _marks.DesiredSize.Width)));
        TextBlock.SetBaselineOffset(this, Baseline);
        return new Size(
            _link.DesiredSize.Width + _marks.DesiredSize.Width,
            Baseline + Math.Max(_link.DesiredSize.Height - _link.Baseline, _marks.DesiredSize.Height - _marks.TextLayout.Baseline));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _link.Arrange(new Rect(new Point(0, Baseline - _link.Baseline), _link.DesiredSize));
        _marks.Arrange(new Rect(new Point(_link.DesiredSize.Width, Baseline - _marks.TextLayout.Baseline), _marks.DesiredSize));
        return finalSize;
    }
}

/// <summary>
/// The phone's own drawing of links in a text: the marks right after one are drawn with it, so that none begins a line.
/// Over the desktop's renderers, which draw everything else.
/// </summary>
internal sealed class MentionLines(IMarkdownMentions mentions, ICommand open) : IMarkViewExtension
{
    public void Register(AvaloniaRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        renderer.ObjectRenderers.Insert(0, new Links(mentions, open));
        renderer.ObjectRenderers.Insert(0, new Words(mentions));

        // Every Markdown text of the phone is given this, so its tables are too.
        PhoneTables.Register(renderer);
    }

    private sealed class Links(IMarkdownMentions mentions, ICommand open) : AvaloniaObjectRenderer<MentionInline>
    {
        protected override void Write(AvaloniaRenderer renderer, MentionInline obj)
        {
            if (mentions.Find(obj.Kind, obj.Id) is not { } mention)
            {
                renderer.WriteInline(new Run(obj.Text));
                return;
            }

            var after = MentionLine.After(obj);
            var line = new MentionWithMarks(new MentionChip { Mention = mention, Command = open, CommandParameter = mention }, after);
            MarkdownSelection.SetCopyText(line, obj.Text + after);
            renderer.WriteInline(new InlineUIContainer(line) { BaselineAlignment = BaselineAlignment.Baseline });
        }
    }

    private sealed class Words(IMarkdownMentions mentions) : AvaloniaObjectRenderer<LiteralInline>
    {
        private readonly LiteralInlineRenderer _words = new();

        protected override void Write(AvaloniaRenderer renderer, LiteralInline obj)
        {
            var drawn = MentionLine.DrawnBefore(obj, m => mentions.Find(m.Kind, m.Id) is not null);
            if (drawn == 0)
            {
                _words.Write(renderer, obj);
            }
            else
            {
                renderer.WriteInline(new Run(obj.Content.ToString()[drawn..]));
            }
        }
    }
}

/// <summary>A person in a text: their name.</summary>
public sealed class PersonMention : ContentControl
{
    public static readonly StyledProperty<MarkdownPerson?> PersonProperty = AvaloniaProperty.Register<PersonMention, MarkdownPerson?>(nameof(Person));

    public static readonly StyledProperty<Guid> IdProperty = AvaloniaProperty.Register<PersonMention, Guid>(nameof(Id));

    public PersonMention() => Write();

    protected override Type StyleKeyOverride => typeof(ContentControl);

    public MarkdownPerson? Person
    {
        get => GetValue(PersonProperty);
        set => SetValue(PersonProperty, value);
    }

    public Guid Id
    {
        get => GetValue(IdProperty);
        set => SetValue(IdProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == PersonProperty)
        {
            Write();
        }
    }

    private void Write() => Content = Ui.Text(Person?.Text ?? "@unknown user", colour: "Text.Accent", bold: Person?.IsMe == true);
}

/// <summary>A command from an action.</summary>
internal sealed class Run<T>(Action<T> run) : ICommand
    where T : class
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => parameter is T;

    public void Execute(object? parameter)
    {
        if (parameter is T value)
        {
            run(value);
        }
    }
}
