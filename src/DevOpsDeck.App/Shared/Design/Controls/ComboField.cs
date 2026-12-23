using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A text field with a list of suggestions that filters as you type and still accepts any typed value: what a pick list
/// read from Azure DevOps needs, since the list can be stale or unreadable. <see cref="Text"/> is the value (typed, or a
/// <see cref="PickOption"/>'s <see cref="PickOption.Value"/> when one is picked); typing also sets
/// <see cref="SearchText"/>, which the owner filters <see cref="ItemsSource"/> by, and opens the list. Down opens the
/// list (all of it) or moves down, Up moves up, Enter picks the highlighted option or keeps what was typed, Esc and Tab
/// close it keeping the text. Under the box: <see cref="Warning"/> (a value the list does not hold: never a block) and
/// <see cref="Note"/> (one quiet line: reading, or why the list could not be read); <see cref="Hint"/> (what the value is,
/// a pipeline's name for its id) sits inside the box at its right. A <see cref="PickOption.Heading"/> names a group of the
/// list and is never picked. Unlike <see cref="SearchPicker"/>, nothing has to be
/// picked.
/// </summary>
[TemplatePart(PartTextBox, typeof(TextBox))]
[TemplatePart(PartPopup, typeof(Popup))]
[TemplatePart(PartList, typeof(ListBox))]
[TemplatePart(PartToggle, typeof(Button))]
public class ComboField : TemplatedControl
{
    public const string PartTextBox = "PART_TextBox";
    public const string PartPopup = "PART_Popup";
    public const string PartList = "PART_List";
    public const string PartToggle = "PART_Toggle";

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<ComboField, string?>(nameof(Text), string.Empty, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> SearchTextProperty =
        AvaloniaProperty.Register<ComboField, string>(nameof(SearchText), string.Empty, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<ComboField, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<bool> IsDropDownOpenProperty =
        AvaloniaProperty.Register<ComboField, bool>(nameof(IsDropDownOpen), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> PlaceholderTextProperty =
        AvaloniaProperty.Register<ComboField, string?>(nameof(PlaceholderText));

    public static readonly StyledProperty<string?> HintProperty =
        AvaloniaProperty.Register<ComboField, string?>(nameof(Hint));

    public static readonly StyledProperty<string?> WarningProperty =
        AvaloniaProperty.Register<ComboField, string?>(nameof(Warning));

    public static readonly StyledProperty<string?> NoteProperty =
        AvaloniaProperty.Register<ComboField, string?>(nameof(Note));

    public static readonly StyledProperty<string> EmptyTextProperty =
        AvaloniaProperty.Register<ComboField, string>(nameof(EmptyText), "No suggestions: what you type is kept");

    public static readonly StyledProperty<bool> IsMonospaceProperty =
        AvaloniaProperty.Register<ComboField, bool>(nameof(IsMonospace));

    public static readonly StyledProperty<double> MaxDropDownHeightProperty =
        AvaloniaProperty.Register<ComboField, double>(nameof(MaxDropDownHeight), 320);

    private TextBox? _textBox;
    private Popup? _popup;
    private ListBox? _list;
    private Button? _toggle;
    private bool _setting;

    static ComboField()
    {
        FocusableProperty.OverrideDefaultValue<ComboField>(false);
    }

    public ComboField()
    {
        // Tunnel, so Enter and Esc are taken before the text box or a default button on the page sees them.
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        AddHandler(LostFocusEvent, OnLostFocusBubble, RoutingStrategies.Bubble);

        // A value put in by the view model (a form loading, a list arriving) moves the text box's caret, which asks the
        // page's scroll viewer to bring the field into view: the page jumped to the last field loaded. Only a field
        // being typed in may scroll the page.
        AddHandler(RequestBringIntoViewEvent, OnRequestBringIntoView, RoutingStrategies.Bubble);
    }

    private void OnRequestBringIntoView(object? sender, RequestBringIntoViewEventArgs e)
    {
        if (_textBox is { IsKeyboardFocusWithin: false } box && e.TargetObject is Visual target
            && (ReferenceEquals(target, box) || box.IsVisualAncestorOf(target)))
        {
            e.Handled = true;
        }
    }

    /// <summary>The value (two-way): typed, or the picked option's value.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>What was typed since the list opened (two-way); empty when it was opened with Down or the toggle.</summary>
    public string SearchText
    {
        get => GetValue(SearchTextProperty);
        set => SetValue(SearchTextProperty, value);
    }

    /// <summary>The suggestions to show: the owner's filtered list, usually of <see cref="PickOption"/>s.</summary>
    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Whether the list is open (two-way).</summary>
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

    /// <summary>What the value is in words, inside the box at its right (a pipeline's name), or null.</summary>
    public string? Hint
    {
        get => GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    /// <summary>A value the list does not hold, said under the box with the warning tone; never a block.</summary>
    public string? Warning
    {
        get => GetValue(WarningProperty);
        set => SetValue(WarningProperty, value);
    }

    /// <summary>One quiet line under the box (reading the list, or why it could not be read), or null.</summary>
    public string? Note
    {
        get => GetValue(NoteProperty);
        set => SetValue(NoteProperty, value);
    }

    /// <summary>What the open list says when nothing matches: that what is typed is kept, unless the owner accepts only some values.</summary>
    public string EmptyText
    {
        get => GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    /// <summary>Whether the value is code (a reference name, an identifier): the box uses the monospace font.</summary>
    public bool IsMonospace
    {
        get => GetValue(IsMonospaceProperty);
        set => SetValue(IsMonospaceProperty, value);
    }

    public double MaxDropDownHeight
    {
        get => GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    /// <summary>The value a pick of <paramref name="item"/> writes: a <see cref="PickOption"/>'s value, else its text.</summary>
    public static string ValueOf(object? item) => item switch
    {
        null => string.Empty,
        PickOption option => option.Value,
        _ => item.ToString() ?? string.Empty,
    };

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_textBox is not null)
        {
            _textBox.TextChanged -= OnTextChanged;
        }

        if (_list is not null)
        {
            _list.RemoveHandler(PointerReleasedEvent, OnListPointerReleased);
            _list.ContainerPrepared -= OnContainerPrepared;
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
        }

        if (_list is not null)
        {
            _list.AddHandler(PointerReleasedEvent, OnListPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
            _list.ContainerPrepared += OnContainerPrepared;
        }

        if (_toggle is not null)
        {
            _toggle.Click += OnToggleClick;
        }

        if (_popup is not null && _textBox is not null)
        {
            _popup.PlacementTarget = _textBox;
        }

        ShowText();
        if (IsDropDownOpen)
        {
            Opened();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            ShowText();
        }
        else if (change.Property == IsDropDownOpenProperty)
        {
            if (change.GetNewValue<bool>())
            {
                Opened();
            }
            else
            {
                SearchText = string.Empty;
            }
        }
    }

    private void OnLostFocusBubble(object? sender, RoutedEventArgs e)
    {
        // Close once focus has settled somewhere else; a click in the list moves focus nowhere, and a click outside is the
        // popup's light dismiss.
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
                    SearchText = string.Empty;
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
                // A highlighted option is picked; with none, what was typed stays.
                if (_list?.SelectedItem is { } item && IsOption(item))
                {
                    Commit(item);
                }
                else
                {
                    IsDropDownOpen = false;
                }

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
        if (_setting || _textBox is null)
        {
            return;
        }

        var typed = _textBox.Text ?? string.Empty;
        if (string.Equals(typed, Text ?? string.Empty, StringComparison.Ordinal))
        {
            return;
        }

        Text = typed;
        SearchText = typed;
        if (!IsDropDownOpen)
        {
            IsDropDownOpen = true;
        }

        // Nothing highlighted while typing: Enter keeps the typed value unless an option was chosen with the arrows.
        if (_list is not null)
        {
            _list.SelectedIndex = -1;
        }
    }

    private void OnToggleClick(object? sender, RoutedEventArgs e)
    {
        if (!IsDropDownOpen)
        {
            SearchText = string.Empty;
        }

        IsDropDownOpen = !IsDropDownOpen;
        _textBox?.Focus();
    }

    private void OnListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Only a release over an option picks it: one on the scroll bar or the list's padding keeps what was typed.
        if (e.InitialPressMouseButton == MouseButton.Left && _list is not null
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } container
            && _list.IsVisualAncestorOf(container) && _list.ItemFromContainer(container) is { } item && IsOption(item))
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

        // The option that is the value now is highlighted when the list opens without typing.
        var items = ItemsSource?.Cast<object>().ToList() ?? [];
        var index = SearchText.Length == 0 ? items.FindIndex(i => IsOption(i) && string.Equals(ValueOf(i), Text, StringComparison.OrdinalIgnoreCase)) : -1;
        _list.SelectedIndex = index;
        if (index >= 0)
        {
            _list.ScrollIntoView(index);
        }
    }

    private void Move(int by)
    {
        if (_list is null)
        {
            return;
        }

        var items = ItemsSource?.Cast<object>().ToList() ?? [];
        if (!items.Any(IsOption))
        {
            _list.SelectedIndex = -1;
            return;
        }

        // Headings are passed by; at either end the highlight stays on the option it is on.
        var next = Math.Clamp(_list.SelectedIndex + by, 0, items.Count - 1);
        while (next >= 0 && next < items.Count && !IsOption(items[next]))
        {
            next += by;
        }

        if (next < 0 || next >= items.Count)
        {
            next = _list.SelectedIndex;
        }

        _list.SelectedIndex = next;
        if (next < 0)
        {
            return;
        }

        // The heading above the first option of a group comes into view with it.
        if (next > 0 && !IsOption(items[next - 1]))
        {
            _list.ScrollIntoView(next - 1);
        }

        _list.ScrollIntoView(next);
    }

    // A heading is no row to point at: no hover, no press.
    private void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e) =>
        e.Container.IsHitTestVisible = _list?.ItemFromContainer(e.Container) is not { } item || IsOption(item);

    private static bool IsOption(object item) => item is not PickOption { IsHeading: true };

    private void Commit(object item)
    {
        Text = ValueOf(item);
        IsDropDownOpen = false;
        _textBox?.SelectAll();
    }

    private void ShowText()
    {
        if (_textBox is null)
        {
            return;
        }

        var text = Text ?? string.Empty;
        if (string.Equals(_textBox.Text ?? string.Empty, text, StringComparison.Ordinal))
        {
            return;
        }

        _setting = true;
        try
        {
            _textBox.Text = text;
            _textBox.CaretIndex = text.Length;
        }
        finally
        {
            _setting = false;
        }
    }
}
