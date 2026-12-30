using System.ComponentModel;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shell;

/// <summary>Draws <see cref="SignInLine"/>. Its buttons hide while the window to sign in is open: the keyboard goes to Cancel then, and back after.</summary>
public partial class SignInLineView : UserControl
{
    private SignInLine? _line;

    public SignInLineView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(false);
        _line = DataContext as SignInLine;
        Follow(true);
    }

    private void Follow(bool on)
    {
        if (_line is null)
        {
            return;
        }

        _line.Way.PropertyChanged -= OnWayChanged;
        _line.Way.SignInCommand.CanExecuteChanged -= OnCanPressChanged;
        _line.TryAgainCommand.CanExecuteChanged -= OnCanPressChanged;
        if (on)
        {
            _line.Way.PropertyChanged += OnWayChanged;
            _line.Way.SignInCommand.CanExecuteChanged += OnCanPressChanged;
            _line.TryAgainCommand.CanExecuteChanged += OnCanPressChanged;
        }
    }

    private void OnWayChanged(object? sender, PropertyChangedEventArgs e) => BringFocusBack();

    private void OnCanPressChanged(object? sender, EventArgs e) => BringFocusBack();

    private void BringFocusBack() => FocusKeeper.BringBack(this, () => [StopButton, SignInButton, AgainButton]);
}
