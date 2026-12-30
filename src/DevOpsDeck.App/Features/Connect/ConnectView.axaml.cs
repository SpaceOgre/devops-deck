using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Connect;

/// <summary>Draws the three steps; the field of the step shown takes the keyboard focus.</summary>
public partial class ConnectView : UserControl
{
    private ConnectViewModel? _steps;

    public ConnectView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _steps?.PropertyChanged -= OnStepsChanged;
        _steps = DataContext as ConnectViewModel;
        _steps?.PropertyChanged += OnStepsChanged;
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FocusStep();
    }

    private void OnStepsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConnectViewModel.Step))
        {
            // Once the step's field is laid out.
            Dispatcher.UIThread.Post(FocusStep, DispatcherPriority.Loaded);
        }
        else if (e.PropertyName == nameof(ConnectViewModel.IsCheckingToken) && _steps is { IsCheckingToken: false, IsTokenStep: true })
        {
            // "Check it" was switched off while it asked.
            FocusKeeper.BringBack(this, () => [CheckButton]);
        }
    }

    private void FocusStep()
    {
        Control? field = _steps?.Step switch
        {
            ConnectStep.Organisation => AddressBox,
            ConnectStep.Token => _steps.SignIn.IsToken ? TokenBox : Ways.GetVisualDescendants().OfType<ChoiceButton>().FirstOrDefault(b => b.IsSelected),
            ConnectStep.Project => ProjectPicker.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(),
            null => null,
        };
        field?.Focus(NavigationMethod.Tab);
    }
}
