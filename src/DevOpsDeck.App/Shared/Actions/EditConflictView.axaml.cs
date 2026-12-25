using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>The other text of an edit that came second, with the two ways on (<see cref="DialogEdit"/>).</summary>
public partial class EditConflictView : UserControl
{
    public EditConflictView() => InitializeComponent();

    /// <summary>Scrolls to the two ways on.</summary>
    public void BringChoicesIntoView() => Choices.BringIntoView();
}
