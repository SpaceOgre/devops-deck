using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A person's card, opened from a person mention (<see cref="PersonMention"/>) or an <see cref="Avatar"/> outside a list
/// row: the picture large (<c>Size.Avatar.Card</c>, from the bytes already kept, or the initials), the display name, "You"
/// for the signed-in user, "Group" for a group, the sign-in name when an answer the app already read carried it, and
/// Copy name / Copy sign-in name. An unknown person (<see cref="UnknownId"/>) says the app could not read who it is and
/// shows the id, selectable, with Copy id. Nothing is read to show it: the name comes with the person, the rest from
/// <see cref="IAvatarSource.Facts"/> and <see cref="IAvatarSource.GetLargeAsync"/>.
/// <para>
/// <see cref="Open"/> shows it in a popup in the window's overlay layer, so it stays inside the window and its keys never
/// reach the page's key router: Esc or a click outside closes it and gives the keyboard back where it was. One card at
/// a time.
/// </para>
/// </summary>
public class PersonCard : TemplatedControl
{
    /// <summary>What an unknown person's card is titled.</summary>
    public const string UnknownTitle = "Unknown user";

    /// <summary>What an unknown person's card says.</summary>
    public const string UnknownText = "DevOpsDeck could not read who this is.";

    /// <summary>What copies a text, set once on the window and inherited by every card in it.</summary>
    public static readonly AttachedProperty<IPersonCardActions?> ActionsProperty =
        AvaloniaProperty.RegisterAttached<PersonCard, Control, IPersonCardActions?>("Actions", inherits: true);

    /// <summary>
    /// Set on a window while something modal holds it (the confirm dialog): no card opens in it then, so a card never
    /// sits over a dialog nor takes its keys. Not inherited: <see cref="Open"/> reads it on the anchor's window.
    /// </summary>
    public static readonly AttachedProperty<bool> IsHeldProperty =
        AvaloniaProperty.RegisterAttached<PersonCard, TopLevel, bool>("IsHeld");

    public static readonly StyledProperty<PersonKey?> PersonProperty =
        AvaloniaProperty.Register<PersonCard, PersonKey?>(nameof(Person));

    public static readonly StyledProperty<Guid?> UnknownIdProperty =
        AvaloniaProperty.Register<PersonCard, Guid?>(nameof(UnknownId));

    public static readonly DirectProperty<PersonCard, string> DisplayNameProperty =
        AvaloniaProperty.RegisterDirect<PersonCard, string>(nameof(DisplayName), o => o.DisplayName);

    public static readonly DirectProperty<PersonCard, string?> SignInNameProperty =
        AvaloniaProperty.RegisterDirect<PersonCard, string?>(nameof(SignInName), o => o.SignInName);

    public static readonly DirectProperty<PersonCard, string?> IdTextProperty =
        AvaloniaProperty.RegisterDirect<PersonCard, string?>(nameof(IdText), o => o.IdText);

    public static readonly DirectProperty<PersonCard, bool> IsMeProperty =
        AvaloniaProperty.RegisterDirect<PersonCard, bool>(nameof(IsMe), o => o.IsMe);

    // The space between the card and what it opened from.
    private const double Gap = 4;

    private static Popup? _open;

    private string _displayName = UnknownTitle;
    private string? _signInName;
    private string? _idText;
    private bool _isMe;

    public PersonCard()
    {
        CopyNameCommand = new RelayCommand(() => Copy($"the name of {DisplayName}", DisplayName), () => Person is not null);
        CopySignInNameCommand = new RelayCommand(
            () => Copy($"the sign-in name of {DisplayName}", SignInName!),
            () => SignInName is not null);
        CopyIdCommand = new RelayCommand(() => Copy("the unknown user's id", IdText!), () => IdText is not null);
        Update();
    }

    /// <summary>The card open now, if any (one at a time).</summary>
    public static PersonCard? Current => _open?.Child as PersonCard;

    public static IPersonCardActions? GetActions(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(ActionsProperty);
    }

    public static void SetActions(Control control, IPersonCardActions? value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(ActionsProperty, value);
    }

    public static bool GetIsHeld(TopLevel top)
    {
        ArgumentNullException.ThrowIfNull(top);
        return top.GetValue(IsHeldProperty);
    }

    /// <summary>Holds or releases the window's cards; holding it closes the card open now.</summary>
    public static void SetIsHeld(TopLevel top, bool value)
    {
        ArgumentNullException.ThrowIfNull(top);
        top.SetValue(IsHeldProperty, value);
        if (value)
        {
            Close();
        }
    }

    /// <summary>Who the card shows; null with <see cref="UnknownId"/>: an unknown person.</summary>
    public PersonKey? Person
    {
        get => GetValue(PersonProperty);
        set => SetValue(PersonProperty, value);
    }

    /// <summary>The id of a person the app could not read (an <c>@unknown user</c> mention), shown when <see cref="Person"/> is null.</summary>
    public Guid? UnknownId
    {
        get => GetValue(UnknownIdProperty);
        set => SetValue(UnknownIdProperty, value);
    }

    /// <summary>The name shown: the person's, or <see cref="UnknownTitle"/>.</summary>
    public string DisplayName
    {
        get => _displayName;
        private set => SetAndRaise(DisplayNameProperty, ref _displayName, value);
    }

    /// <summary>The sign-in name an answer carried for the person, or null (not known, a group, unknown).</summary>
    public string? SignInName
    {
        get => _signInName;
        private set => SetAndRaise(SignInNameProperty, ref _signInName, value);
    }

    /// <summary>An unknown person's id (upper case, as Azure DevOps writes it), or null.</summary>
    public string? IdText
    {
        get => _idText;
        private set => SetAndRaise(IdTextProperty, ref _idText, value);
    }

    /// <summary>Whether it is the signed-in user.</summary>
    public bool IsMe
    {
        get => _isMe;
        private set => SetAndRaise(IsMeProperty, ref _isMe, value);
    }

    public ICommand CopyNameCommand { get; }

    public ICommand CopySignInNameCommand { get; }

    public ICommand CopyIdCommand { get; }

    /// <summary>
    /// Shows the card for <paramref name="person"/> (or, when null, the unknown <paramref name="unknownId"/>) under
    /// <paramref name="anchor"/>, closing any other card first. The keyboard goes into the card and comes back to what had
    /// it when the card closes. Returns the card, or null while the anchor's window is held (<see cref="IsHeldProperty"/>:
    /// a dialog is open), when nothing opens.
    /// </summary>
    public static PersonCard? Open(Control anchor, PersonKey? person, Guid? unknownId = null)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        Close();
        var top = TopLevel.GetTopLevel(anchor);
        if (top is not null && GetIsHeld(top))
        {
            return null;
        }

        var back = top?.FocusManager?.GetFocusedElement();
        var card = new PersonCard { Person = person, UnknownId = person is null ? unknownId : null };
        Avatar.SetSource(card, Avatar.GetSource(anchor));
        SetActions(card, GetActions(anchor));
        var placement = PlacementOf(anchor, top);
        var popup = new Popup
        {
            Child = card,
            PlacementTarget = anchor,
            Placement = placement,
            VerticalOffset = placement == PlacementMode.TopEdgeAlignedLeft ? -Gap : Gap,
            IsLightDismissEnabled = true,
            ShouldUseOverlayLayer = true,
        };

        // A logical parent, so the card takes the window's theme and resources (as a template's popup does).
        ((ISetLogicalParent)popup).SetParent(anchor);
        popup.Closed += (_, _) =>
        {
            ((ISetLogicalParent)popup).SetParent(null);
            if (ReferenceEquals(_open, popup))
            {
                _open = null;
            }

            if (back is IInputElement element && (element is not Visual visual || TopLevel.GetTopLevel(visual) is not null))
            {
                element.Focus(NavigationMethod.Tab);
            }
        };
        // The popup is placed before the card has its size; once it has, it is placed again (the offset nudged and set
        // back), so a card above its anchor sits above it rather than sliding over it.
        card.SizeChanged += (_, _) =>
        {
            var offset = popup.VerticalOffset;
            popup.VerticalOffset = offset + 1;
            popup.VerticalOffset = offset;
        };
        _open = popup;
        popup.IsOpen = true;
        Dispatcher.UIThread.Post(card.FocusFirst, DispatcherPriority.Input);
        return card;
    }

    /// <summary>
    /// Below the anchor when it sits in the upper half of the window, else above it (a card is shorter than half the
    /// smallest window), left edges aligned; the popup still slides to stay inside the window.
    /// </summary>
    public static PlacementMode PlacementOf(Control anchor, TopLevel? top)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        if (top is null || anchor.TranslatePoint(default, top) is not { } at)
        {
            return PlacementMode.BottomEdgeAlignedLeft;
        }

        return at.Y + (anchor.Bounds.Height / 2) > top.Bounds.Height / 2
            ? PlacementMode.TopEdgeAlignedLeft
            : PlacementMode.BottomEdgeAlignedLeft;
    }

    /// <summary>Closes the card open now, if any.</summary>
    public static void Close()
    {
        var open = _open;
        _open = null;
        open?.IsOpen = false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == PersonProperty || change.Property == UnknownIdProperty || change.Property == Avatar.SourceProperty)
        {
            Update();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Update();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && ReferenceEquals(Current, this))
        {
            Close();
            e.Handled = true;
        }
    }

    // The first button (Copy name, or Copy id), so Esc and Tab work at once.
    private void FocusFirst()
    {
        ApplyTemplate();
        UpdateLayout();
        var first = this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.IsEnabled);
        if (first is not null)
        {
            first.Focus(NavigationMethod.Tab);
        }
        else
        {
            Focus(NavigationMethod.Tab);
        }
    }

    private void Copy(string what, string text)
    {
        GetActions(this)?.Copy(what, text);
        Close();
    }

    private void Update()
    {
        var person = Person;
        var facts = person is null ? PersonFacts.None : Avatar.GetSource(this)?.Facts(person) ?? PersonFacts.None;
        DisplayName = person?.Name ?? UnknownTitle;
        SignInName = person is { IsGroup: false } ? facts.SignInName : null;
        IsMe = facts.IsMe;
        IdText = person is null && UnknownId is { } id ? id.ToString("D").ToUpperInvariant() : null;
        PseudoClasses.Set(":unknown", person is null);
        PseudoClasses.Set(":group", person?.IsGroup == true);
        PseudoClasses.Set(":me", IsMe);
        PseudoClasses.Set(":signin", SignInName is not null);
        Avalonia.Automation.AutomationProperties.SetName(this, person is null ? UnknownTitle : $"{DisplayName}, person card");
        ((RelayCommand)CopyNameCommand).NotifyCanExecuteChanged();
        ((RelayCommand)CopySignInNameCommand).NotifyCanExecuteChanged();
        ((RelayCommand)CopyIdCommand).NotifyCanExecuteChanged();
    }
}
