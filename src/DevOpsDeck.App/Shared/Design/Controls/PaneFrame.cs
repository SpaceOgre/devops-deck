using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A page's pane (the list, the detail pane) as one place the keys can go: while <see cref="IsActive"/> it draws the
/// focus mark, a frame round the pane in <c>FocusRing</c> (the Accent family, the colour that reaches 3:1 on every
/// surface; Accent itself is 2.9:1 on the dark panel), 1 px and 2 px on top, over its content so nothing moves. In a pane that is
/// not active the selected list row and the link cursor turn neutral (<c>Surface.Selected.Inactive</c>). It can take the
/// keyboard focus itself (a pane with nothing focusable under the cursor); it draws no focus ring of its own, the frame
/// is the mark. Pseudo-class <c>:active</c>. Knows nothing of the pane focus: the page binds <see cref="IsActive"/>.
/// </summary>
public class PaneFrame : ContentControl
{
    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<PaneFrame, bool>(nameof(IsActive));

    static PaneFrame()
    {
        FocusableProperty.OverrideDefaultValue<PaneFrame>(true);
    }

    /// <summary>Whether the keys go to this pane.</summary>
    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsActiveProperty)
        {
            PseudoClasses.Set(":active", change.GetNewValue<bool>());
        }
    }
}
