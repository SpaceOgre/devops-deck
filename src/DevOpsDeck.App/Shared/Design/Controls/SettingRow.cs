using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One thing the user can change or do: its name, at most one short line, and its control at the right (under the text
/// where there is no room beside it: <see cref="SettingRowPanel"/>). <see cref="Detail"/> is content under both, as wide
/// as the row. The row gives its control the name and the line for a screen reader when the control has none of its own,
/// and a click on the text flips a <see cref="Switch"/>. Rows stand in a <see cref="SettingCard"/>.
/// </summary>
[PseudoClasses(":problem")]
[TemplatePart("PART_Text", typeof(Control))]
public class SettingRow : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SettingRow, string?>(nameof(Title));

    public static readonly StyledProperty<string?> TitleNoteProperty =
        AvaloniaProperty.Register<SettingRow, string?>(nameof(TitleNote));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<SettingRow, string?>(nameof(Description));

    public static readonly StyledProperty<int> MaxDescriptionLinesProperty =
        AvaloniaProperty.Register<SettingRow, int>(nameof(MaxDescriptionLines));

    public static readonly StyledProperty<bool> IsProblemProperty =
        AvaloniaProperty.Register<SettingRow, bool>(nameof(IsProblem));

    public static readonly StyledProperty<object?> LeadingProperty =
        AvaloniaProperty.Register<SettingRow, object?>(nameof(Leading));

    public static readonly StyledProperty<object?> DetailProperty =
        AvaloniaProperty.Register<SettingRow, object?>(nameof(Detail));

    private Control? _text;
    private Control? _named;

    static SettingRow()
    {
        FocusableProperty.OverrideDefaultValue<SettingRow>(false);
        IsProblemProperty.Changed.AddClassHandler<SettingRow>((row, _) => row.PseudoClasses.Set(":problem", row.IsProblem));
        TitleProperty.Changed.AddClassHandler<SettingRow>((row, _) => row.NameControl());
        DescriptionProperty.Changed.AddClassHandler<SettingRow>((row, _) =>
        {
            row.NameControl();
            row.TellWhole();
        });
        ContentProperty.Changed.AddClassHandler<SettingRow>((row, _) => row.NameControl());
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>A few muted words after the name (<c>checked 12:41</c>).</summary>
    public string? TitleNote
    {
        get => GetValue(TitleNoteProperty);
        set => SetValue(TitleNoteProperty, value);
    }

    /// <summary>The one line under the name, or null for none. Longer explanations belong in Help.</summary>
    public string? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    /// <summary>
    /// How many lines the text under the name may take, for text of any length (what the user wrote): the rest is cut with
    /// an ellipsis, and the whole is the text's tooltip. 0: no limit.
    /// </summary>
    public int MaxDescriptionLines
    {
        get => GetValue(MaxDescriptionLinesProperty);
        set => SetValue(MaxDescriptionLinesProperty, value);
    }

    /// <summary>The line says that something needs attention: shown in the waiting tone.</summary>
    public bool IsProblem
    {
        get => GetValue(IsProblemProperty);
        set => SetValue(IsProblemProperty, value);
    }

    /// <summary>An icon before the name.</summary>
    public object? Leading
    {
        get => GetValue(LeadingProperty);
        set => SetValue(LeadingProperty, value);
    }

    /// <summary>Content under the text and the control, as wide as the row.</summary>
    public object? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnApplyTemplate(e);
        _text?.PointerReleased -= OnTextReleased;
        _text = e.NameScope.Find<Control>("PART_Text");
        _text?.PointerReleased += OnTextReleased;
        TellWhole();
    }

    private void TellWhole()
    {
        if (_text is not null && MaxDescriptionLines > 0)
        {
            ToolTip.SetTip(_text, Description);
        }
    }

    private void OnTextReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left && !e.Handled && Content is Switch toggle && sender is Control text
            && new Rect(text.Bounds.Size).Contains(e.GetPosition(text)))
        {
            toggle.Flip();
            e.Handled = true;
        }
    }

    // A button names itself by its own words ("Replace…"); a switch, a list or a field has none.
    private void NameControl()
    {
        if (Content is not Control control || control is Panel or Decorator || control is Button and not Switch)
        {
            _named = null;
            return;
        }

        if (!ReferenceEquals(_named, control))
        {
            if (control.IsSet(AutomationProperties.NameProperty))
            {
                return;
            }

            _named = control;
        }

        AutomationProperties.SetName(control, Title);
        AutomationProperties.SetHelpText(control, Description);
    }
}

/// <summary>
/// Lays out a <see cref="SettingRow"/>'s text and control: beside each other while the text keeps
/// <see cref="MinTextWidth"/> (or all it needs, when that is less), else the control under the text. A third child, the
/// detail, goes under both; while it takes no room (hidden) it leaves no gap.
/// </summary>
public class SettingRowPanel : Panel
{
    public static readonly StyledProperty<double> MinTextWidthProperty =
        AvaloniaProperty.Register<SettingRowPanel, double>(nameof(MinTextWidth));

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<SettingRowPanel, double>(nameof(ColumnSpacing));

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<SettingRowPanel, double>(nameof(RowSpacing));

    public static readonly StyledProperty<double> DetailSpacingProperty =
        AvaloniaProperty.Register<SettingRowPanel, double>(nameof(DetailSpacing));

    public static readonly StyledProperty<double> MinRowHeightProperty =
        AvaloniaProperty.Register<SettingRowPanel, double>(nameof(MinRowHeight));

    private bool _stacked;

    static SettingRowPanel()
    {
        AffectsMeasure<SettingRowPanel>(MinTextWidthProperty, ColumnSpacingProperty, RowSpacingProperty, DetailSpacingProperty, MinRowHeightProperty);
    }

    public double MinTextWidth
    {
        get => GetValue(MinTextWidthProperty);
        set => SetValue(MinTextWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>The gap above the detail.</summary>
    public double DetailSpacing
    {
        get => GetValue(DetailSpacingProperty);
        set => SetValue(DetailSpacingProperty, value);
    }

    /// <summary>The least height of the text and its control, so rows with a switch are as high as rows with a button.</summary>
    public double MinRowHeight
    {
        get => GetValue(MinRowHeightProperty);
        set => SetValue(MinRowHeightProperty, value);
    }

    /// <summary>Whether the control stands under the text.</summary>
    public bool IsStacked => _stacked;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children is not [var text, var control, var detail])
        {
            return base.MeasureOverride(availableSize);
        }

        var width = availableSize.Width;
        control.Measure(availableSize.WithHeight(double.PositiveInfinity));
        text.Measure(Size.Infinity);
        var gap = control.DesiredSize.Width > 0 ? ColumnSpacing : 0;
        var left = width - control.DesiredSize.Width - gap;
        _stacked = gap > 0 && left < Math.Min(MinTextWidth, text.DesiredSize.Width);
        text.Measure(new Size(_stacked ? width : Math.Max(0, left), double.PositiveInfinity));
        var (t, c) = (text.DesiredSize, control.DesiredSize);
        detail.Measure(availableSize.WithHeight(double.PositiveInfinity));
        var d = detail.DesiredSize;
        var row = _stacked
            ? new Size(Math.Max(t.Width, c.Width), t.Height + RowSpacing + c.Height)
            : new Size(t.Width + gap + c.Width, Math.Max(t.Height, c.Height));
        return new Size(Math.Max(row.Width, d.Width), Math.Max(row.Height, MinRowHeight) + DetailHeight(d));
    }

    private double DetailHeight(Size detail) => detail.Height > 0 ? DetailSpacing + detail.Height : 0;

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children is not [var text, var control, var detail])
        {
            return base.ArrangeOverride(finalSize);
        }

        var c = control.DesiredSize;
        var d = detail.DesiredSize;
        var height = Math.Max(0, finalSize.Height - DetailHeight(d));
        detail.Arrange(new Rect(0, finalSize.Height - d.Height, finalSize.Width, d.Height));
        if (_stacked)
        {
            text.Arrange(new Rect(0, 0, finalSize.Width, text.DesiredSize.Height));
            control.Arrange(new Rect(0, text.DesiredSize.Height + RowSpacing, Math.Min(c.Width, finalSize.Width), c.Height));
            return finalSize;
        }

        var left = Math.Max(0, finalSize.Width - c.Width - (c.Width > 0 ? ColumnSpacing : 0));
        text.Arrange(new Rect(0, (height - text.DesiredSize.Height) / 2, left, text.DesiredSize.Height));
        control.Arrange(new Rect(finalSize.Width - c.Width, (height - c.Height) / 2, c.Width, c.Height));
        return finalSize;
    }
}
