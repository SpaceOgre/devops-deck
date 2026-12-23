using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.PullRequests;

public partial class FileTreeView : UserControl
{
    /// <summary>A row's indent: its depth times the token given as the parameter (<c>Size.FileTree.Indent</c>).</summary>
    public static readonly IValueConverter Indent = new IndentConverter();

    /// <summary>The margin round the header (filter box and buttons).</summary>
    public static readonly StyledProperty<Thickness> HeaderMarginProperty =
        AvaloniaProperty.Register<FileTreeView, Thickness>(nameof(HeaderMargin));

    /// <summary>The margin round the rows.</summary>
    public static readonly StyledProperty<Thickness> RowsMarginProperty =
        AvaloniaProperty.Register<FileTreeView, Thickness>(nameof(RowsMargin));

    private FileTreeViewModel? _tree;

    public FileTreeView()
    {
        InitializeComponent();
        FindKeys.SetHandlesFind(this, true);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Bubble);
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    public Thickness HeaderMargin
    {
        get => GetValue(HeaderMarginProperty);
        set => SetValue(HeaderMarginProperty, value);
    }

    public Thickness RowsMargin
    {
        get => GetValue(RowsMarginProperty);
        set => SetValue(RowsMarginProperty, value);
    }

    /// <summary>The tree's scroll viewer (the pane remembers where the Files tab was scrolled to).</summary>
    public ScrollViewer ScrollViewer => Scroll;

    /// <summary>Gives the keyboard to the rows: the cursor's row when it is made, else the list itself.</summary>
    public void FocusRows()
    {
        if (_tree?.Current is { } row)
        {
            if (Items.ContainerFromItem(row) is { } container
                && container.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Focusable && b.Classes.Contains("ghost") && !b.Classes.Contains("icon")) is { } button)
            {
                button.Focus(NavigationMethod.Tab);
                return;
            }

            var index = _tree.Rows.IndexOf(row);
            if (index >= 0)
            {
                Items.ScrollIntoView(index);
            }
        }

        Items.Focus(NavigationMethod.Tab);
    }

    /// <summary>Gives the keyboard to the filter box, its text selected.</summary>
    public void FocusFilter()
    {
        FilterBox.Focus(NavigationMethod.Tab);
        FilterBox.SelectAll();
    }

    /// <summary>
    /// Narrower than <c>Size.FileTree</c> (a column beside a diff dragged or squeezed below its default), the rows drop their
    /// browser button (<c>narrow</c>), so a file's name keeps room for its end; Shift+Enter and the diff header still open
    /// it in the browser.
    /// </summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var narrowBelow = this.FindResource("Size.FileTree") is double width ? width : double.NaN;
        Classes.Set("narrow", e.NewSize.Width < narrowBelow);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HeaderMarginProperty)
        {
            Header.Margin = HeaderMargin;
        }
        else if (change.Property == RowsMarginProperty)
        {
            Items.Margin = RowsMargin;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _tree?.ScrollRequested -= OnScrollRequested;
        _tree = DataContext as FileTreeViewModel;
        _tree?.ScrollRequested += OnScrollRequested;
    }

    // The open file, or the cursor moved by a key: brought into view once laid out (rows are made as they come into view).
    private void OnScrollRequested(object? sender, FileTreeRow row)
    {
        if (!IsEffectivelyVisible)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                var index = _tree?.Rows.IndexOf(row) ?? -1;
                if (index >= 0)
                {
                    Items.ScrollIntoView(index);
                }
            },
            DispatcherPriority.Loaded);
    }

    // A press on a row puts the cursor there, so the keys go on from the row clicked.
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => c.DataContext is FileTreeRow)?.DataContext is FileTreeRow row)
        {
            _tree?.PutCursor(row);
        }
    }

    // Ctrl+F in the tree finds in the tree (the page's own filter keeps Ctrl+F elsewhere); in the box, Esc clears the
    // filter, then gives the keyboard back to the rows; Down and Enter go to the rows.
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_tree is null)
        {
            return;
        }

        if ((e.Key, e.KeyModifiers) == (Key.F, KeyModifiers.Control))
        {
            FocusFilter();
            e.Handled = true;
            return;
        }

        if (!ReferenceEquals(e.Source, FilterBox))
        {
            return;
        }

        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Escape, KeyModifiers.None):
                if (_tree.IsFiltering)
                {
                    _tree.ClearFilter();
                }
                else
                {
                    FocusRows();
                }

                e.Handled = true;
                break;
            case (Key.Down or Key.Enter, KeyModifiers.None):
                if (_tree.Current is null)
                {
                    _tree.Move(1);
                }

                FocusRows();
                e.Handled = true;
                break;
        }
    }

    // "/" in the tree (not in its box): the filter box, as "/" is the list's filter key elsewhere.
    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (e.Text == "/" && e.Source is not TextBox)
        {
            FocusFilter();
            e.Handled = true;
        }
    }

    private sealed class IndentConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is int depth && parameter is double step ? Math.Max(0, depth) * step : 0d;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
