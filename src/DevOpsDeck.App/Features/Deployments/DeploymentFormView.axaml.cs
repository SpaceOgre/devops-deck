using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>The choices of a Deploy, Redeploy or Roll back dialog (<see cref="DeploymentForm"/>).</summary>
public partial class DeploymentFormView : UserControl
{
    public DeploymentFormView() => InitializeComponent();

    // The button goes while the branches are read: the keyboard goes to the field above it, never out of the dialog.
    private void OnReadAgain(object? sender, RoutedEventArgs e) =>
        (sender as Control)?.GetVisualParent()?.GetVisualChildren().OfType<ComboField>().FirstOrDefault()?
            .GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();
}
