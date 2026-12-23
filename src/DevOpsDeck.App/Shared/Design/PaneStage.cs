using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// The view side of the narrow stage: in a window too narrow for three columns the side pane is drawn over
/// the page's detail pane, its strip on top, the list's selection as its first tab. The window finds the page's detail
/// pane by <see cref="IsDetailProperty"/> (set by <see cref="ListKeyboard.Attach"/>, so every page with a list and a
/// detail pane has it with no code of its own) and sets <see cref="TopInsetProperty"/> on the page area, an inherited
/// value the detail pane takes as its top margin, so the strip sits above it like a tab over its pane and nothing of the
/// detail pane is covered.
/// </summary>
public static class PaneStage
{
    public static readonly RoutedEvent<PaneExpansionEventArgs> ExpansionRequestedEvent =
        RoutedEvent.Register<Control, PaneExpansionEventArgs>("PaneExpansionRequested", RoutingStrategies.Bubble);

    internal static readonly AttachedProperty<bool> ExpansionActiveProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("ExpansionActive", typeof(PaneStage), inherits: true);

    /// <summary>Marks a page's detail pane (its <c>PaneFrame</c>).</summary>
    public static readonly AttachedProperty<bool> IsDetailProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsDetail", typeof(PaneStage));

    /// <summary>How far the detail pane starts below the page's top: the stage's strip height, 0 otherwise. Inherited.</summary>
    public static readonly AttachedProperty<double> TopInsetProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("TopInset", typeof(PaneStage), inherits: true);

    /// <summary>
    /// The list pane is hidden (Ctrl+B, <c>PaneFocus.IsListHidden</c>), set by the window on the page area. Inherited: a
    /// page's <see cref="ListPaneSplitter"/> hides its list and divider (only hidden: the list keeps its rows and scroll
    /// position) and gives the detail pane the width.
    /// </summary>
    public static readonly AttachedProperty<bool> ListHiddenProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("ListHidden", typeof(PaneStage), inherits: true);

    /// <summary>
    /// The page's own footer is not shown, set by the window on the page area while an item has the main area: the window's
    /// one footer is under all the panes then. Inherited.
    /// </summary>
    public static readonly AttachedProperty<bool> FooterHiddenProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("FooterHidden", typeof(PaneStage), inherits: true);

    public static bool GetFooterHidden(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(FooterHiddenProperty);
    }

    public static void SetFooterHidden(Control control, bool value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(FooterHiddenProperty, value);
    }

    public static bool GetIsDetail(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(IsDetailProperty);
    }

    public static void SetIsDetail(Control control, bool value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(IsDetailProperty, value);
    }

    public static bool GetListHidden(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(ListHiddenProperty);
    }

    public static void SetListHidden(Control control, bool value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(ListHiddenProperty, value);
    }

    public static double GetTopInset(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(TopInsetProperty);
    }

    public static void SetTopInset(Control control, double value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(TopInsetProperty, value);
    }

    /// <summary>Marks <paramref name="detail"/> as the page's detail pane and keeps its top margin at the stage's inset.</summary>
    internal static void AttachDetail(Control detail)
    {
        SetIsDetail(detail, true);
        void Apply() => detail.Margin = new Thickness(0, GetTopInset(detail), 0, 0);
        detail.PropertyChanged += (_, e) =>
        {
            if (e.Property == TopInsetProperty)
            {
                Apply();
            }
        };
        detail.AttachedToVisualTree += (_, _) => Apply();
        Apply();
    }
}

/// <summary>Temporarily gives a pane the content area while its existing controls and key router stay attached.</summary>
public sealed class PaneExpansionEventArgs(Action? exit)
    : RoutedEventArgs(PaneStage.ExpansionRequestedEvent)
{
    /// <summary>The callback to exit when the shell navigates elsewhere. Null releases the content area.</summary>
    public Action? Exit { get; } = exit;
}
