using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// Shows a page's <see cref="IRowSelection"/> on a <see cref="ListBox"/>, one way: the view model's selection is the
/// only truth, the list highlights it when it holds that row and nothing otherwise, and a click or key in the list
/// selects its row in the view model. Use it instead of binding <c>SelectedItem</c> two way when several lists share
/// one selection: <c>&lt;ListBox design:ListSelection.Rows="{Binding Detail.Selection}" /&gt;</c>.
/// </summary>
/// <remarks>
/// Why not a two way binding: in Avalonia a <see cref="ListBox"/> that holds a selection writes null back when it is
/// given a row it does not hold (another list's row), and when its selected row is moved or replaced (as
/// <c>KeyedListDiffer</c> does on a refresh). And a selection set while a list is still handling a collection
/// change makes it highlight another row than the one selected. Either leaves a row highlighted with an empty detail
/// pane, and clicking it does nothing. Here the list never writes null, and the highlight is set again once the
/// change is done.
/// </remarks>
public static class ListSelection
{
    public static readonly AttachedProperty<IRowSelection?> RowsProperty =
        AvaloniaProperty.RegisterAttached<ListBox, IRowSelection?>("Rows", typeof(ListSelection));

    private static readonly AttachedProperty<Link?> _linkProperty =
        AvaloniaProperty.RegisterAttached<ListBox, Link?>("Link", typeof(ListSelection));

    static ListSelection() => RowsProperty.Changed.AddClassHandler<ListBox>(OnRowsChanged);

    public static IRowSelection? GetRows(ListBox list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return list.GetValue(RowsProperty);
    }

    public static void SetRows(ListBox list, IRowSelection? value)
    {
        ArgumentNullException.ThrowIfNull(list);
        list.SetValue(RowsProperty, value);
    }

    private static void OnRowsChanged(ListBox list, AvaloniaPropertyChangedEventArgs e)
    {
        list.GetValue(_linkProperty)?.Dispose();
        list.SetValue(_linkProperty, e.NewValue is IRowSelection rows ? new Link(list, rows) : null);
    }

    private sealed class Link : IDisposable
    {
        private readonly ListBox _list;
        private readonly IRowSelection _rows;
        private bool _attached;
        private bool _syncing;
        private bool _pending;

        public Link(ListBox list, IRowSelection rows)
        {
            _list = list;
            _rows = rows;
            _list.AttachedToVisualTree += OnAttached;
            _list.DetachedFromVisualTree += OnDetached;
            if (_list.IsAttachedToVisualTree())
            {
                Attach();
            }
        }

        public void Dispose()
        {
            _list.AttachedToVisualTree -= OnAttached;
            _list.DetachedFromVisualTree -= OnDetached;
            Detach();
        }

        private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e) => Attach();

        private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e) => Detach();

        private void Attach()
        {
            if (_attached)
            {
                return;
            }

            _attached = true;
            _rows.SelectionChanged += OnRowsSelectionChanged;
            _list.SelectionChanged += OnListSelectionChanged;
            _list.Items.CollectionChanged += OnItemsChanged;
            _list.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
            Sync();
        }

        private void Detach()
        {
            if (!_attached)
            {
                return;
            }

            _attached = false;
            _rows.SelectionChanged -= OnRowsSelectionChanged;
            _list.SelectionChanged -= OnListSelectionChanged;
            _list.Items.CollectionChanged -= OnItemsChanged;
            _list.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        }

        // The view model's selection or the list's rows changed, perhaps in the middle of a collection change the
        // list has not handled yet: show it once the change is done.
        private void OnRowsSelectionChanged(object? sender, EventArgs e) => Post();

        private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Post();

        // A row picked in the list (click, keys) selects it in the view model. A list that cleared or moved its own
        // selection (its row moved, was replaced, or another list's row was selected) changes nothing: the highlight
        // is set again from the view model.
        private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_syncing || _pending)
            {
                return;
            }

            if (_list.SelectedItem is { } item)
            {
                if (_rows.HasKept)
                {
                    // Selecting another row takes the kept one out of its list, which a list that is still raising its own
                    // selection change cannot handle (it throws): once it is done.
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (_attached && ReferenceEquals(_list.SelectedItem, item))
                        {
                            _rows.SelectRow(item);
                        }
                    });
                    return;
                }

                _rows.SelectRow(item);
            }
            else
            {
                Post();
            }
        }

        // A click on a row always selects it, also when the list already shows it selected (the list then raises no
        // selection change).
        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed
                || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } container
                || !ReferenceEquals(container.FindAncestorOfType<ListBox>(), _list)
                || _list.ItemFromContainer(container) is not { } item)
            {
                return;
            }

            _rows.SelectRow(item);
            Post();
        }

        private void Post()
        {
            if (_pending)
            {
                return;
            }

            _pending = true;
            Dispatcher.UIThread.Post(() =>
            {
                _pending = false;
                Sync();
            });
        }

        private void Sync()
        {
            if (!_attached)
            {
                return;
            }

            var wanted = _rows.SelectedItem;
            var shown = wanted is not null && _list.Items.Contains(wanted) ? wanted : null;
            if (ReferenceEquals(_list.SelectedItem, shown))
            {
                return;
            }

            _syncing = true;
            try
            {
                _list.SelectedItem = shown;
            }
            finally
            {
                _syncing = false;
            }
        }
    }
}
