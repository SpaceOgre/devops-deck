using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A <c>&lt;details&gt;</c> section of a <see cref="MarkdownView"/>: a row with a chevron and the summary, which opens
/// and closes the Markdown under it (<see cref="Body"/>, filled by the renderer). The row is a button: a click, Enter or
/// Space toggles it, and it shows the focus ring. Pseudo-class <c>:expanded</c>. The row and the body are siblings in
/// <see cref="Section"/>, the block the view shows, because MarkView finds selectable text only through panels: inside
/// a templated control the section's text could not be selected or copied.
/// </summary>
[TemplatePart(HeaderPart, typeof(Button))]
[PseudoClasses(":expanded")]
public class MarkdownDetails : TemplatedControl
{
    public const string HeaderPart = "PART_Header";

    public static readonly StyledProperty<string?> SummaryProperty =
        AvaloniaProperty.Register<MarkdownDetails, string?>(nameof(Summary));

    public static readonly StyledProperty<InlineCollection?> SummaryInlinesProperty =
        AvaloniaProperty.Register<MarkdownDetails, InlineCollection?>(nameof(SummaryInlines));

    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<MarkdownDetails, bool>(nameof(IsExpanded));

    public static readonly StyledProperty<double> SpacingProperty =
        StackPanel.SpacingProperty.AddOwner<MarkdownDetails>();

    public static readonly StyledProperty<Thickness> BodyMarginProperty =
        AvaloniaProperty.Register<MarkdownDetails, Thickness>(nameof(BodyMargin));

    public static readonly StyledProperty<double> HeaderGapProperty =
        AvaloniaProperty.Register<MarkdownDetails, double>(nameof(HeaderGap));

    private Button? _header;

    static MarkdownDetails()
    {
        IsExpandedProperty.Changed.AddClassHandler<MarkdownDetails>((d, e) =>
        {
            d.PseudoClasses.Set(":expanded", e.GetNewValue<bool>());
            d.Body.IsVisible = e.GetNewValue<bool>();
        });
    }

    public MarkdownDetails()
    {
        // Built here, not in the template, because the renderer writes into the body before the template is applied.
        Body = new StackPanel { IsVisible = false };
        Body.Bind(StackPanel.SpacingProperty, this.GetObservable(SpacingProperty));
        Body.Bind(MarginProperty, this.GetObservable(BodyMarginProperty));
        Section = new StackPanel { Children = { this, Body } };
        Section.Bind(StackPanel.SpacingProperty, this.GetObservable(HeaderGapProperty));
    }

    /// <summary>The summary's text for the header's accessible name.</summary>
    public string? Summary
    {
        get => GetValue(SummaryProperty);
        set => SetValue(SummaryProperty, value);
    }

    /// <summary>The styled label shown in the header.</summary>
    public InlineCollection? SummaryInlines
    {
        get => GetValue(SummaryInlinesProperty);
        set => SetValue(SummaryInlinesProperty, value);
    }

    /// <summary>Whether the section is open.</summary>
    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    /// <summary>The space between the blocks inside.</summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>The blocks inside the section, shown while it is open.</summary>
    public StackPanel Body { get; }

    /// <summary>The whole section as one block: this row, then <see cref="Body"/>.</summary>
    public StackPanel Section { get; }

    /// <summary>The body's indent under the row.</summary>
    public Thickness BodyMargin
    {
        get => GetValue(BodyMarginProperty);
        set => SetValue(BodyMarginProperty, value);
    }

    /// <summary>The space between the row and the body.</summary>
    public double HeaderGap
    {
        get => GetValue(HeaderGapProperty);
        set => SetValue(HeaderGapProperty, value);
    }

    /// <summary>Opens a closed section and closes an open one.</summary>
    public void Toggle() => IsExpanded = !IsExpanded;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnApplyTemplate(e);
        _header?.Click -= OnHeaderClick;
        _header = e.NameScope.Find<Button>(HeaderPart);
        _header?.Click += OnHeaderClick;
    }

    private void OnHeaderClick(object? sender, RoutedEventArgs e)
    {
        Toggle();
        e.Handled = true;
    }
}
