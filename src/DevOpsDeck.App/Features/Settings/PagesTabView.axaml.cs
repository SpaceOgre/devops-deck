using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>Settings › Pages. Moving a row keeps the focus on that row's button.</summary>
public partial class PagesTabView : UserControl
{
    private PagesViewModel? _viewModel;

    public PagesTabView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _viewModel?.RowMoved -= OnRowMoved;
        _viewModel = DataContext as PagesViewModel;
        _viewModel?.RowMoved += OnRowMoved;
    }

    // Once the rows are laid out again. At the list's end that button is off: the row's other one takes the focus.
    private void OnRowMoved(object? sender, RowMovedEventArgs e) => Dispatcher.UIThread.Post(
        () =>
        {
            var buttons = this.GetVisualDescendants().OfType<ReorderRow>()
                .FirstOrDefault(r => ReferenceEquals(r.DataContext, e.Row))?
                .GetVisualDescendants().OfType<Button>().Where(b => b is not Switch).ToList();
            if (buttons is not { Count: >= 2 })
            {
                return;
            }

            var button = buttons[e.Delta < 0 ? 0 : 1];
            (button.IsEffectivelyEnabled ? button : buttons[e.Delta < 0 ? 1 : 0]).Focus(NavigationMethod.Directional);
        },
        DispatcherPriority.Background);
}
