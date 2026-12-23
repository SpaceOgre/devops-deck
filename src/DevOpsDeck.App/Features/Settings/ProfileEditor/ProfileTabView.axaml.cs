using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>Settings › Team profile (<see cref="ProfileEditorViewModel"/>).</summary>
public partial class ProfileTabView : UserControl
{
    public ProfileTabView() => InitializeComponent();

    private void OnRefLostFocus(object? sender, RoutedEventArgs e) => ((sender as Control)?.DataContext as DeployModeEditor)?.CommitRef();
}
