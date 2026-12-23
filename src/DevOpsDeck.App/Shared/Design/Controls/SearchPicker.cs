using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A drop-down to pick one item from a long list by typing: the field shows the picked item; typing opens the list
/// and sets <see cref="SearchText"/>, which the owner filters <see cref="ItemsSource"/> by (usually through
/// <see cref="SearchPickerItems{T}"/>). Up and Down move through the list, Enter picks, Esc closes and keeps the
/// pick, and the list scrolls. Items show their <see cref="object.ToString"/> unless <see cref="ItemTemplate"/> is set.
/// </summary>
[TemplatePart(PartTextBox, typeof(TextBox))]
[TemplatePart(PartPopup, typeof(Popup))]
[TemplatePart(PartList, typeof(ListBox))]
[TemplatePart(PartToggle, typeof(Button))]
public class SearchPicker : TemplatedControl
{
    public const string PartTextBox = "PART_TextBox";
    public const string PartPopup = "PART_Popup";
    public const string PartList = "PART_List";
    public const string PartToggle = "PART_Toggle";

    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<SearchPicker, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<object?> SelectedItemProperty =
        AvaloniaProperty.Register<SearchPicker, object?>(nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> SearchTextProperty =
        AvaloniaProperty.Register<SearchPicker, string>(nameof(SearchText), string.Empty, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsDropDownOpenProperty =
        AvaloniaProperty.Register<SearchPicker, bool>(nameof(IsDropDownOpen));

    public static readonly StyledProperty<string?> PlaceholderTextProperty =
        AvaloniaProperty.Register<SearchPicker, string?>(nameof(PlaceholderText));

    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty =
        AvaloniaProperty.Register<SearchPicker, IDataTemplate?>(nameof(ItemTemplate));

    public static readonly StyledProperty<double> MaxDropDownHeightProperty =
        AvaloniaProperty.Register<SearchPicker, double>(nameof(MaxDropDownHeight), 320);

    private TextBox? _textBox;
    private Popup? _popup;
    private ListBox? _list;
    private Button? _toggle;
    private string _shownText = string.Empty;
    private INotifyCollectionChanged? _watched;

    static SearchPicker()
    {
        FocusableProperty.OverrideDefaultValue<SearchPicker>(false);
    }

    public SearchPicker()
    {
        // Tunnel, so Enter and Esc are taken before the text box or a default button on the page sees them.
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        AddHandler(LostFocusEvent, OnLostFocusBubble, RoutingStrategies.Bubble);
    }

    /// <summary>The items to show: the owner's filtered list.</summary>
    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>The picked item (two-way).</summary>
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>What is typed while the list is open; empty when it is closed (two-way).</summary>
    public string SearchText
    {
        get => GetValue(SearchTextProperty);
        set => SetValue(SearchTextProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    public string? PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public double MaxDropDownHeight
    {
        get => GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_textBox is not null)
        {
            _textBox.TextChanged -= OnTextChanged;
            _textBox.GotFocus -= OnTextBoxGotFocus;
        }

        if (_list is not null)
        {
            _list.RemoveHandler(PointerReleasedEvent, OnListPointerReleased);
        }

        if (_toggle is not null)
        {
            _toggle.Click -= OnToggleClick;
        }

        base.OnApplyTemplate(e);
        _textBox = e.NameScope.Find<TextBox>(PartTextBox);
        _popup = e.NameScope.Find<Popup>(PartPopup);
        _list = e.NameScope.Find<ListBox>(PartList);
        _toggle = e.NameScope.Find<Button>(PartToggle);
        if (_textBox is not null)
        {
            _textBox.TextChanged += OnTextChanged;
            _textBox.GotFocus += OnTextBoxGotFocus;
        }

        if (_list is not null)
        {
            _list.AddHandler(PointerReleasedEvent, OnListPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        if (_toggle is not null)
        {
            _toggle.Click += OnToggleClick;
        }

        if (_popup is not null && _textBox is not null)
        {
            _popup.PlacementTarget = _textBox;
        }

        ShowSelected();
        if (IsDropDownOpen)
        {
            Opened();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == SelectedItemProperty && !IsDropDownOpen)
        {
            ShowSelected();
        }
        else if (change.Property == IsDropDownOpenProperty)
        {
            if (change.GetNewValue<bool>())
            {
                Opened();
            }
            else
            {
                // Closed by a pick, Esc or focus leaving: the picked name shows, selected, so typing replaces it.
                Watch(null);
                SearchText = string.Empty;
                ShowSelected();
                _textBox?.SelectAll();
            }
        }
        else if (change.Property == ItemsSourceProperty && IsDropDownOpen)
        {
            Watch(ItemsSource);
            HighlightIfNone();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Watch(null);
        base.OnDetachedFromVisualTree(e);
    }

    // The items may arrive while the list is open (read when it opens): the picked one is then highlighted, or Enter would pick nothing.
    private void Watch(IEnumerable? items)
    {
        if (_watched is not null)
        {
            _watched.CollectionChanged -= OnItemsChanged;
        }

        _watched = items as INotifyCollectionChanged;
        if (_watched is not null)
        {
            _watched.CollectionChanged += OnItemsChanged;
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => HighlightIfNone();

    // Posted, so the list has taken the change itself first.
    private void HighlightIfNone() => Dispatcher.UIThread.Post(() =>
    {
        if (IsDropDownOpen && _list is { SelectedIndex: < 0 })
        {
            HighlightPicked();
        }
    });

    private void OnLostFocusBubble(object? sender, RoutedEventArgs e)
    {
        // Close once focus has settled somewhere else; a click in the list moves focus nowhere, and a click outside
        // is the popup's light dismiss.
        Dispatcher.UIThread.Post(() =>
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
            if (focused is not null && !this.IsVisualAncestorOf(focused) && !(_popup?.Child?.IsVisualAncestorOf(focused) ?? false))
            {
                IsDropDownOpen = false;
            }
        });
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                if (!IsDropDownOpen)
                {
                    IsDropDownOpen = true;
                }
                else
                {
                    Move(1);
                }

                e.Handled = true;
                break;
            case Key.Up when IsDropDownOpen:
                Move(-1);
                e.Handled = true;
                break;
            case Key.Enter when IsDropDownOpen:
                Commit(_list?.SelectedItem);
                e.Handled = true;
                break;
            case Key.Escape when IsDropDownOpen:
                IsDropDownOpen = false;
                e.Handled = true;
                break;
            case Key.Tab when IsDropDownOpen:
                IsDropDownOpen = false;
                break;
        }
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        // TextChanged is raised after the change, so a text this control set itself is recognised by its value.
        if (_textBox is null || string.Equals(_textBox.Text ?? string.Empty, _shownText, StringComparison.Ordinal))
        {
            return;
        }

        _shownText = _textBox.Text ?? string.Empty;

        SearchText = _textBox.Text ?? string.Empty;
        IsDropDownOpen = true;
        Highlight(0);
    }

    // The picked name is selected when the field gets focus, so typing starts a new search instead of appending to it.
    private void OnTextBoxGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!IsDropDownOpen)
        {
            Dispatcher.UIThread.Post(() => _textBox?.SelectAll());
        }
    }

    private void OnToggleClick(object? sender, RoutedEventArgs e)
    {
        IsDropDownOpen = !IsDropDownOpen;
        _textBox?.Focus();
    }

    private void OnListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Only a release over an option picks it: one on the scroll bar or the list's padding keeps the list open.
        if (e.InitialPressMouseButton == MouseButton.Left && _list is not null
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } container
            && _list.IsVisualAncestorOf(container) && _list.ItemFromContainer(container) is { } item)
        {
            Commit(item);
            _textBox?.Focus();
        }
    }

    private void Opened()
    {
        if (_list is null)
        {
            return;
        }

        _list.MinWidth = Bounds.Width;
        Watch(ItemsSource);
        HighlightPicked();
        if (string.IsNullOrEmpty(SearchText))
        {
            _textBox?.SelectAll();
        }
    }

    private void HighlightPicked()
    {
        var index = SelectedItem is null ? 0 : Items().IndexOf(SelectedItem);
        Highlight(index < 0 ? 0 : index);
    }

    private void Move(int by)
    {
        if (_list is null)
        {
            return;
        }

        Highlight(_list.SelectedIndex + by);
    }

    private void Highlight(int index)
    {
        if (_list is null)
        {
            return;
        }

        var count = Items().Count;
        if (count == 0)
        {
            _list.SelectedIndex = -1;
            return;
        }

        _list.SelectedIndex = Math.Clamp(index, 0, count - 1);
        _list.ScrollIntoView(_list.SelectedIndex);
    }

    private void Commit(object? item)
    {
        if (item is not null)
        {
            SelectedItem = item;
        }

        IsDropDownOpen = false;
    }

    private void ShowSelected()
    {
        if (_textBox is null)
        {
            return;
        }

        _shownText = IsDropDownOpen && SearchText.Length > 0 ? SearchText : SelectedItem?.ToString() ?? string.Empty;
        _textBox.Text = _shownText;
        _textBox.CaretIndex = _shownText.Length;
    }

    private List<object> Items() => ItemsSource?.Cast<object>().ToList() ?? [];
}
