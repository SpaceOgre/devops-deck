using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DevOpsDeck.App.Shared.Design.Gallery;

public partial class CompositeView : UserControl
{
    /// <summary>
    /// Gives the selected row keyboard focus once loaded, so the composite shows the focus ring. The full gallery
    /// turns it off, because it focuses one of its own samples instead.
    /// </summary>
    public static readonly StyledProperty<bool> FocusSelectionOnLoadProperty =
        AvaloniaProperty.Register<CompositeView, bool>(nameof(FocusSelectionOnLoad), true);

    public CompositeView() => InitializeComponent();

    public bool FocusSelectionOnLoad
    {
        get => GetValue(FocusSelectionOnLoadProperty);
        set => SetValue(FocusSelectionOnLoadProperty, value);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (FocusSelectionOnLoad)
        {
            PullRequestList.ContainerFromIndex(0)?.Focus(NavigationMethod.Tab);
        }
    }
}
