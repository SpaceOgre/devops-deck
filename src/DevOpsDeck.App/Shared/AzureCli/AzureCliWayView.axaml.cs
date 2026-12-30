using System.ComponentModel;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>Draws <see cref="AzureCliWay"/>. "Sign in…" hides while its window is open: the keyboard goes to Cancel then, and back after.</summary>
public partial class AzureCliWayView : UserControl
{
    private AzureCliWay? _way;

    public AzureCliWayView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _way?.PropertyChanged -= OnWayChanged;
        _way?.SignInCommand.CanExecuteChanged -= OnCanSignInChanged;
        _way = DataContext as AzureCliWay;
        _way?.PropertyChanged += OnWayChanged;
        _way?.SignInCommand.CanExecuteChanged += OnCanSignInChanged;
    }

    private void OnWayChanged(object? sender, PropertyChangedEventArgs e) => BringFocusBack();

    private void OnCanSignInChanged(object? sender, EventArgs e) => BringFocusBack();

    private void BringFocusBack() => FocusKeeper.BringBack(this, () => [StopButton, SignInButton]);
}
