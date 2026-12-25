using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>
/// The content of the Edit dialog of a variable group (<see cref="EditGroupForm"/>). A new row gets the keyboard, and a text with
/// line breaks is pasted whole: a box of one line would keep its first line only.
/// </summary>
public partial class EditGroupFormView : UserControl
{
    private EditGroupForm? _form;

    public EditGroupFormView()
    {
        InitializeComponent();
        AddHandler(TextBox.PastingFromClipboardEvent, OnPasting, RoutingStrategies.Bubble);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _form?.RowAdded -= OnRowAdded;
        _form = DataContext as EditGroupForm;
        _form?.RowAdded += OnRowAdded;
    }

    private static void OnPasting(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox { Name: "ValueBox", DataContext: EditGroupRow row })
        {
            row.IsPasting = true;
        }
    }

    private void OnRowAdded(object? sender, EditGroupRow row) => Dispatcher.UIThread.Post(
        () =>
        {
            if (_form?.Rows.IndexOf(row) is not { } index || index < 0)
            {
                return;
            }

            RowList.ScrollIntoView(index);
            UpdateLayout();
            RowList.ContainerFromIndex(index)?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Name == "NameBox")?.Focus(NavigationMethod.Tab);
        },
        DispatcherPriority.Loaded);
}
