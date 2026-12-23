using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A button with its text and its shortcut as a <see cref="KeyHint"/>: <c>[Approve  A]</c>. Set <see cref="Action"/>
/// to take the text, the keys and the tooltip from the slice's <see cref="ActionDescriptor"/>, or set <see cref="Text"/>
/// and <see cref="Keys"/> (no keys: no key hint). Set <see cref="For"/> to a detail view model's <see cref="BoundAction"/>
/// to take its descriptor and its command in one binding. Looks like any button: the classes <c>primary</c> and
/// <c>ghost</c> apply.
/// </summary>
public class ActionButton : Button
{
    public static readonly StyledProperty<ActionDescriptor?> ActionProperty =
        AvaloniaProperty.Register<ActionButton, ActionDescriptor?>(nameof(Action));

    public static readonly StyledProperty<BoundAction?> ForProperty =
        AvaloniaProperty.Register<ActionButton, BoundAction?>(nameof(For));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<ActionButton, string?>(nameof(Text));

    public static readonly StyledProperty<string?> KeysProperty =
        AvaloniaProperty.Register<ActionButton, string?>(nameof(Keys));

    public static readonly StyledProperty<Control?> LeadingProperty =
        AvaloniaProperty.Register<ActionButton, Control?>(nameof(Leading));

    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly KeyHint _keys = new() { IsVisible = false };
    private readonly StackPanel _panel;

    public ActionButton()
    {
        _panel = new StackPanel { Orientation = Orientation.Horizontal, Children = { _text, _keys } };
        _panel.Bind(StackPanel.SpacingProperty, _panel.GetResourceObservable("Space.2"));
        Content = _panel;
    }

    /// <summary>The action whose label, shortcut and tooltip the button shows.</summary>
    public ActionDescriptor? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    /// <summary>
    /// The action on the selected row (<see cref="BoundActions{TSubject}"/>): sets <see cref="Action"/> and the command,
    /// which is disabled while the action does not apply.
    /// </summary>
    public BoundAction? For
    {
        get => GetValue(ForProperty);
        set => SetValue(ForProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The shortcut (<c>A</c>, <c>Shift+C</c>); null or empty shows no key hint.</summary>
    public string? Keys
    {
        get => GetValue(KeysProperty);
        set => SetValue(KeysProperty, value);
    }

    /// <summary>A small element before the text, such as a state's <see cref="ColourDot"/>; null shows none.</summary>
    public Control? Leading
    {
        get => GetValue(LeadingProperty);
        set => SetValue(LeadingProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ForProperty)
        {
            SetCurrentValue(CommandProperty, For?.Command);
            if (For is { } bound)
            {
                SetCurrentValue(ActionProperty, bound.Action);
            }
        }
        else if (change.Property == ActionProperty && Action is { } action)
        {
            SetCurrentValue(TextProperty, action.Label);
            SetCurrentValue(KeysProperty, action.Shortcut);
            SetCurrentValue(ToolTip.TipProperty, action.ToolTip);
        }
        else if (change.Property == TextProperty)
        {
            _text.Text = Text;
        }
        else if (change.Property == KeysProperty)
        {
            _keys.Keys = Keys;
            _keys.IsVisible = !string.IsNullOrEmpty(Keys);
        }
        else if (change.Property == LeadingProperty)
        {
            if (change.OldValue is Control old)
            {
                _ = _panel.Children.Remove(old);
            }

            if (Leading is { } leading)
            {
                _panel.Children.Insert(0, leading);
            }
        }
    }
}
