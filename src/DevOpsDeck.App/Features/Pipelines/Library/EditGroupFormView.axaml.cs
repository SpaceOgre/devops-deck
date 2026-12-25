using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>
/// The content of the Edit dialog of a variable group (<see cref="EditGroupForm"/>). A new row gets the keyboard, and a text with
/// line breaks is pasted whole: a box of one line would keep its first line only. Only the rows in view are made, so Tab goes from
/// row to row here: by itself it would leave the table at the last one drawn.
/// </summary>
public partial class EditGroupFormView : UserControl
{
    private EditGroupForm? _form;

    public EditGroupFormView()
    {
        InitializeComponent();
        AddHandler(TextBox.PastingFromClipboardEvent, OnPasting, RoutingStrategies.Bubble);
        AddHandler(Button.ClickEvent, OnClick, RoutingStrategies.Bubble);
        AddHandler(KeyDownEvent, OnKeyDownFirst, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, (_, e) => ReplaceHidden(e.Source), RoutingStrategies.Tunnel);

        // The row with the keyboard stays made when it is scrolled away, so it keeps the keyboard.
        RowList.AddHandler(GotFocusEvent, (_, e) => KeyboardNavigation.SetTabOnceActiveElement(RowList, ContainerOf(e.Source)), RoutingStrategies.Bubble);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _form?.RowAdded -= OnRowAdded;
        _form?.RowDropped -= OnRowDropped;
        _form = DataContext as EditGroupForm;
        _form?.RowAdded += OnRowAdded;
        _form?.RowDropped += OnRowDropped;
    }

    // "Make secret" goes when it is pressed, and the keyboard with it: the row's value is next.
    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button { Name: "SecretButton" } button && ContainerOf(button) is { } row)
        {
            Dispatcher.UIThread.Post(() => BoxIn(row, "ValueBox")?.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
        }
    }

    private static TextBox? BoxIn(Control? row, string name) => row?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Name == name);

    private static void OnPasting(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox { Name: "ValueBox", DataContext: EditGroupRow row })
        {
            ReplaceHidden(e.Source);
            row.IsPasting = true;
        }
    }

    // Typing into a hidden value nobody typed replaces all of it.
    private static void ReplaceHidden(object? source)
    {
        if (source is TextBox { Name: "ValueBox", DataContext: EditGroupRow { TypingReplaces: true } } box)
        {
            box.SelectAll();
        }
    }

    private Control? ContainerOf(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => ReferenceEquals(c.GetVisualParent(), RowList.ItemsPanelRoot));

    private void OnKeyDownFirst(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Back or Key.Delete)
        {
            ReplaceHidden(e.Source);
        }

        if (e.Key != Key.Tab || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift) || _form is not { Rows.Count: > 0 } form || e.Source is not Control from)
        {
            return;
        }

        var step = e.KeyModifiers == KeyModifiers.Shift ? -1 : 1;
        int row;
        if (ContainerOf(from) is { DataContext: EditGroupRow current } container)
        {
            var stops = Stops(container);
            var next = stops.IndexOf(from) + step;
            if (stops.Contains(from) && next >= 0 && next < stops.Count)
            {
                stops[next].Focus(NavigationMethod.Tab);
                e.Handled = true;
                return;
            }

            row = form.Rows.IndexOf(current) + step;
        }
        else if (step > 0 && ReferenceEquals(from, DescriptionBox))
        {
            row = 0;
        }
        else if (step < 0 && ReferenceEquals(from, AddVariableButton))
        {
            row = form.Rows.Count - 1;
        }
        else
        {
            return;
        }

        if (row < 0)
        {
            DescriptionBox.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
        else if (row >= form.Rows.Count)
        {
            AddVariableButton.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
        else
        {
            e.Handled = FocusRow(row, first: step > 0);
        }
    }

    // What the keyboard stops at in a row, in order.
    private static List<Control> Stops(Control row) =>
    [
        .. row.GetVisualDescendants().OfType<Control>()
            .Where(c => c is TextBox or Button && c is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && c.FindAncestorOfType<TextBox>() is null),
    ];

    private bool FocusRow(int index, bool first)
    {
        RowList.ScrollIntoView(index);
        UpdateLayout();
        if (RowList.ContainerFromIndex(index) is not { } container || Stops(container) is not { Count: > 0 } stops)
        {
            return false;
        }

        container.BringIntoView();
        return stops[first ? 0 : ^1].Focus(NavigationMethod.Tab);
    }

    // The next row has its place now; its first box, so a key held on "Remove" does not take that one too.
    private void OnRowDropped(object? sender, int index) => Dispatcher.UIThread.Post(
        () =>
        {
            if (_form is not { Rows.Count: > 0 and var count } || !FocusRow(Math.Clamp(index, 0, count - 1), first: true))
            {
                AddVariableButton.Focus(NavigationMethod.Tab);
            }
        },
        DispatcherPriority.Loaded);

    private void OnRowAdded(object? sender, EditGroupRow row) => Dispatcher.UIThread.Post(
        () =>
        {
            if (_form?.Rows.IndexOf(row) is not { } index || index < 0)
            {
                return;
            }

            RowList.ScrollIntoView(index);
            UpdateLayout();
            BoxIn(RowList.ContainerFromIndex(index), "NameBox")?.Focus(NavigationMethod.Tab);
        },
        DispatcherPriority.Loaded);
}
