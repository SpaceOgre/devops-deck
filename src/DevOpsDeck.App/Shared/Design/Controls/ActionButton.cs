using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A button with its text and its shortcut as a <see cref="KeyHint"/>: <c>[Approve  A]</c>. Set <see cref="Action"/>
/// to take the text, the keys and the tooltip from the slice's <see cref="ActionDescriptor"/>, or set <see cref="Text"/>
/// and <see cref="Keys"/> (no keys: no key hint). Set <see cref="For"/> to a detail view model's <see cref="BoundAction"/>
/// to take its descriptor and its command in one binding. Looks like any button: the classes <c>primary</c> and
/// <c>ghost</c> apply. In an <see cref="ActionRow"/> its key is quiet, and it shortens and goes to More as the row says.
/// </summary>
public class ActionButton : Button, IActionRowItem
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

    public static readonly StyledProperty<string?> ShortTextProperty =
        AvaloniaProperty.Register<ActionButton, string?>(nameof(ShortText));

    private readonly ActionFace _face = new();

    public ActionButton() => Content = _face;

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

    /// <summary>The text a narrow <see cref="ActionRow"/> shows instead; null: it does not shorten.</summary>
    public string? ShortText
    {
        get => GetValue(ShortTextProperty);
        set => SetValue(ShortTextProperty, value);
    }

    /// <summary>A small element before the text, such as a state's <see cref="ColourDot"/>; null shows none.</summary>
    public Control? Leading
    {
        get => GetValue(LeadingProperty);
        set => SetValue(LeadingProperty, value);
    }

    ActionFace IActionRowItem.Face => _face;

    IReadOnlyList<MenuEntry> IActionRowItem.Entries =>
        [For is { } bound ? MenuEntry.For(bound) with { Text = Text ?? bound.Action.Label, Keys = Keys, Parameter = CommandParameter, IsOff = !IsEnabled }
            : new MenuEntry(Text ?? string.Empty, Command) { Name = Action?.Name, Keys = Keys, Parameter = CommandParameter, IsOff = !IsEnabled }];

    string? IActionRowItem.Reason => For?.UnavailableReason;

    protected override Type StyleKeyOverride => typeof(Button);

    protected override AutomationPeer OnCreateAutomationPeer() => new ActionButtonAutomationPeer(this);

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
            // The words a view gives the button stay; else it says what its action does.
            if (string.IsNullOrEmpty(Text) || Text == change.GetOldValue<ActionDescriptor?>()?.Label)
            {
                SetCurrentValue(TextProperty, action.Label);
            }

            SetCurrentValue(KeysProperty, action.Shortcut);
            SetCurrentValue(ToolTip.TipProperty, action.ToolTip);
        }
        else if (change.Property == TextProperty)
        {
            _face.Text = Text;
        }
        else if (change.Property == ShortTextProperty)
        {
            _face.ShortText = ShortText;
        }
        else if (change.Property == KeysProperty)
        {
            _face.Keys = Keys;
        }
        else if (change.Property == LeadingProperty)
        {
            _face.Leading = Leading;
        }
    }
}

/// <summary>An action's button: its whole text as the name, whatever of it shows, and its key.</summary>
internal sealed class ActionButtonAutomationPeer(ActionButton owner) : ButtonAutomationPeer(owner)
{
    protected override string? GetNameCore() => AutomationProperties.GetName(owner) is { Length: > 0 } name ? name : owner.Text;

    protected override string? GetAcceleratorKeyCore() => owner.Keys;
}
