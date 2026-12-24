using Avalonia.Controls;
using Avalonia.Threading;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>A <see cref="MergeQueueTextField"/>: the box, its part menu, or the expression. A part put in gives the box the focus back.</summary>
public partial class MergeQueueTextFieldView : UserControl
{
    private MergeQueueTextField? _field;

    public MergeQueueTextFieldView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _field?.Inserted -= OnInserted;
        _field = DataContext as MergeQueueTextField;
        _field?.Inserted += OnInserted;
    }

    // After the menu, which gives the focus back to its button. A box that gets the focus may select or move its caret.
    private void OnInserted(object? sender, EventArgs e)
    {
        var caret = _field?.Caret ?? 0;
        Dispatcher.UIThread.Post(() =>
        {
            if (EntryBox.Focus())
            {
                EntryBox.SelectionStart = EntryBox.SelectionEnd = EntryBox.CaretIndex = caret;
            }
        });
    }
}
