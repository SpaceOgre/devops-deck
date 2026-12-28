using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The footer of every page with a list and a detail pane (home, Pull requests, Sprints, Pipelines), under all its panes
/// so it stays while the list is hidden: the router's notice, then one line of hints that give way in a stated order
/// when it is narrow (<see cref="PaneFooterHints"/>, <see cref="PaneFooterGiveWay"/>): the chip (the focused pane and
/// what its keys act on), that pane's keys, the side pane's tab keys, O, the selection's kind keys (the page's own,
/// given as <see cref="ContentControl.Content"/>, then those of <see cref="Extra"/>), the hide keys and Ctrl+K; left of it, "Azure DevOps is slowing you down"
/// while <see cref="Connection.Slowdown"/> says so.
/// </summary>
public class PaneFooter : ContentControl
{
    public static readonly StyledProperty<PaneFocus?> PanesProperty =
        AvaloniaProperty.Register<PaneFooter, PaneFocus?>(nameof(Panes));

    public static readonly StyledProperty<string?> SubjectProperty =
        AvaloniaProperty.Register<PaneFooter, string?>(nameof(Subject));

    public static readonly StyledProperty<bool> HasFilterProperty =
        AvaloniaProperty.Register<PaneFooter, bool>(nameof(HasFilter));

    public static readonly StyledProperty<string?> DetailEscProperty =
        AvaloniaProperty.Register<PaneFooter, string?>(nameof(DetailEsc));

    public static readonly StyledProperty<PaneLinkWords?> LinkWordsProperty =
        AvaloniaProperty.Register<PaneFooter, PaneLinkWords?>(nameof(LinkWords));

    public static readonly StyledProperty<object?> ExtraProperty =
        AvaloniaProperty.Register<PaneFooter, object?>(nameof(Extra));

    /// <summary>Set on the window, for every footer in it.</summary>
    public static readonly AttachedProperty<Slowdown?> SlowdownProperty =
        AvaloniaProperty.RegisterAttached<PaneFooter, Control, Slowdown?>("Slowdown", inherits: true);

    public static readonly DirectProperty<PaneFooter, PaneFooterHints?> HintsProperty =
        AvaloniaProperty.RegisterDirect<PaneFooter, PaneFooterHints?>(nameof(Hints), f => f.Hints);

    public static Slowdown? GetSlowdown(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(SlowdownProperty);
    }

    public static void SetSlowdown(Control control, Slowdown? value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(SlowdownProperty, value);
    }

    /// <summary>Whether Azure DevOps is slowing the user down, which the footer says.</summary>
    public Slowdown? Slowdown => GetValue(SlowdownProperty);

    /// <summary>The window's pane focus.</summary>
    public PaneFocus? Panes
    {
        get => GetValue(PanesProperty);
        set => SetValue(PanesProperty, value);
    }

    /// <summary>The page's selection as the keys name it (<c>!4821</c>), or null when nothing is selected.</summary>
    public string? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    /// <summary>The page has a filter box that <c>/</c> focuses.</summary>
    public bool HasFilter
    {
        get => GetValue(HasFilterProperty);
        set => SetValue(HasFilterProperty, value);
    }

    /// <summary>What Esc does in the detail pane when the page's detail takes it first (<c>stages</c>); null: back to the list.</summary>
    public string? DetailEsc
    {
        get => GetValue(DetailEscProperty);
        set => SetValue(DetailEscProperty, value);
    }

    /// <summary>What the detail pane's cursor walks and Enter does there, when its rows are not links.</summary>
    public PaneLinkWords? LinkWords
    {
        get => GetValue(LinkWordsProperty);
        set => SetValue(LinkWordsProperty, value);
    }

    /// <summary>
    /// More of the selection's keys, shown only where there is room: they give way first
    /// (<see cref="PaneFooterGiveWay.Extra"/>). Shown with the kind's keys, after them.
    /// </summary>
    public object? Extra
    {
        get => GetValue(ExtraProperty);
        set => SetValue(ExtraProperty, value);
    }

    /// <summary>What the footer shows now, worked out from <see cref="Panes"/> and <see cref="Subject"/>.</summary>
    public PaneFooterHints? Hints
    {
        get;
        private set => SetAndRaise(HintsProperty, ref field, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == PaneStage.FooterHiddenProperty)
        {
            ClipToBounds = change.GetNewValue<bool>();
            InvalidateMeasure();
        }
        else if (change.Property == PanesProperty)
        {
            Hints?.Dispose();
            Hints = Panes is { } panes ? new PaneFooterHints(panes) { Subject = Subject, HasFilter = HasFilter, DetailEsc = DetailEsc, LinkWords = LinkWords } : null;
        }
        else if (change.Property == SubjectProperty && Hints is { } hints)
        {
            hints.Subject = Subject;
        }
        else if (change.Property == HasFilterProperty && Hints is { } withFilter)
        {
            withFilter.HasFilter = HasFilter;
        }
        else if (change.Property == DetailEscProperty && Hints is { } withEsc)
        {
            withEsc.DetailEsc = DetailEsc;
        }
        else if (change.Property == LinkWordsProperty && Hints is { } withWords)
        {
            withWords.LinkWords = LinkWords;
        }
    }

    /// <summary>Takes no room while the window shows its own footer (<see cref="PaneStage.FooterHiddenProperty"/>).</summary>
    protected override Size MeasureOverride(Size availableSize) =>
        PaneStage.GetFooterHidden(this) ? default : base.MeasureOverride(availableSize);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        // The page's view may be shown again: its hints follow the focus again then.
        Hints?.Dispose();
        Hints = null;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Hints is null && Panes is { } panes)
        {
            Hints = new PaneFooterHints(panes) { Subject = Subject, HasFilter = HasFilter, DetailEsc = DetailEsc, LinkWords = LinkWords };
        }
    }
}
