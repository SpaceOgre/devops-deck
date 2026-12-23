using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A drop-down to tick several items of a long list: a button that says what is ticked (<see cref="Text"/>), and, open, a
/// box that filters the list by typing, buttons that tick or untick the items shown or tick them all, and one check box
/// per item. The items are a <see cref="CheckListItems"/> the owner keeps. Opening puts the keyboard in the box; Tab goes
/// on to the buttons and the check boxes (Space ticks); Esc closes and gives the keyboard back to the button. A click
/// outside closes it too. Unlike <see cref="SearchPicker"/> (one pick, by typing in its own field) nothing closes it on
/// a tick: several are expected.
/// </summary>
[TemplatePart(PartButton, typeof(Button))]
[TemplatePart(PartPopup, typeof(Popup))]
[TemplatePart(PartSearch, typeof(TextBox))]
public class CheckListPicker : TemplatedControl
{
    public const string PartButton = "PART_Button";
    public const string PartPopup = "PART_Popup";
    public const string PartSearch = "PART_Search";

    public static readonly StyledProperty<CheckListItems?> ItemsProperty =
        AvaloniaProperty.Register<CheckListPicker, CheckListItems?>(nameof(Items));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<CheckListPicker, string?>(nameof(Text));

    public static readonly StyledProperty<bool> IsDropDownOpenProperty =
        AvaloniaProperty.Register<CheckListPicker, bool>(nameof(IsDropDownOpen), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> PlaceholderTextProperty =
        AvaloniaProperty.Register<CheckListPicker, string?>(nameof(PlaceholderText), "Find");

    public static readonly StyledProperty<string> TickAllTextProperty =
        AvaloniaProperty.Register<CheckListPicker, string>(nameof(TickAllText), "Tick all");

    public static readonly StyledProperty<double> MaxDropDownHeightProperty =
        AvaloniaProperty.Register<CheckListPicker, double>(nameof(MaxDropDownHeight), 320);

    private Button? _button;
    private Popup? _popup;
    private TextBox? _search;

    static CheckListPicker()
    {
        FocusableProperty.OverrideDefaultValue<CheckListPicker>(false);
    }

    public CheckListPicker()
    {
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    /// <summary>The items and their ticks.</summary>
    public CheckListItems? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    /// <summary>What the button says: <c>All pipelines</c>, <c>12 of 15 pipelines</c>.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Whether the list is open (two-way, so a chip elsewhere can open it).</summary>
    public bool IsDropDownOpen
    {
        get => GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    /// <summary>The search box's placeholder.</summary>
    public string? PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    /// <summary>The words of the button that ticks every item: <c>Show all</c>.</summary>
    public string TickAllText
    {
        get => GetValue(TickAllTextProperty);
        set => SetValue(TickAllTextProperty, value);
    }

    public double MaxDropDownHeight
    {
        get => GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _button?.Click -= OnButtonClick;
        _popup?.Opened -= OnPopupOpened;
        _popup?.Child?.RemoveHandler(KeyDownEvent, OnKeyDownTunnel);
        _button = e.NameScope.Find<Button>(PartButton);
        _popup = e.NameScope.Find<Popup>(PartPopup);
        _search = e.NameScope.Find<TextBox>(PartSearch);
        _button?.Click += OnButtonClick;
        _popup?.Opened += OnPopupOpened;

        // The popup's content sits in the overlay layer, outside this control's visual tree: Esc there is caught on it.
        _popup?.Child?.AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsDropDownOpenProperty)
        {
            PseudoClasses.Set(":open", IsDropDownOpen);
        }
    }

    private void OnButtonClick(object? sender, RoutedEventArgs e) => IsDropDownOpen = !IsDropDownOpen;

    // Open: the keyboard goes to the search box (after the popup has laid out).
    private void OnPopupOpened(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => _search?.Focus(NavigationMethod.Tab), DispatcherPriority.Input);

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsDropDownOpen)
        {
            IsDropDownOpen = false;
            _button?.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
    }
}
