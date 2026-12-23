using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A person as a circle: their picture once it has loaded, drawn over their initials, which show until then and
/// whenever there is none (neutral <c>Avatar.Background</c> and <c>Avatar.Foreground</c>, never a hue per person). A
/// group shows <c>Icon.Group</c> and never reads a picture. The tooltip is the name. Sizes are classes: <c>row</c>
/// (16 px, beside a row's author), <c>comment</c> (20 px: comments, reviewers, approvers) and <c>header</c> (28 px).
/// <para>
/// The picture comes from the <see cref="Source"/> inherited from the window (<see cref="IAvatarSource"/>), asked once
/// the avatar is on screen (its effective viewport meets its bounds), so a long list reads only what is shown. View
/// models give a <see cref="PersonKey"/>; they never hold a picture. A person sent without a descriptor takes the one the
/// connection learned for their id (<see cref="IAvatarSource.Resolve"/>), and while none is known the avatar listens
/// for it (<see cref="IAvatarSource.DescriptorLearned"/>), so one already on screen shows the picture once it is.
/// </para>
/// <para>
/// A click opens the person's <see cref="PersonCard"/>, except inside a list row (a <see cref="ListBoxItem"/>), where the
/// click selects the row as before and opens nothing (<see cref="OpensCardHere"/>); <see cref="OpensCard"/> false turns
/// it off. The pointer is a hand where it opens one. An avatar never takes the keyboard (not a tab stop): the card opens
/// from the keyboard through a person mention. The card's own avatar is <see cref="IsLarge"/>: it shows the picture as
/// large as the card needs, from the bytes already kept, and never asks the network.
/// </para>
/// </summary>
public class Avatar : TemplatedControl
{
    /// <summary>The picture source, set once on the window and inherited by every avatar in it.</summary>
    public static readonly AttachedProperty<IAvatarSource?> SourceProperty =
        AvaloniaProperty.RegisterAttached<Avatar, Control, IAvatarSource?>("Source", inherits: true);

    public static readonly StyledProperty<PersonKey?> PersonProperty =
        AvaloniaProperty.Register<Avatar, PersonKey?>(nameof(Person));

    public static readonly DirectProperty<Avatar, string> InitialsProperty =
        AvaloniaProperty.RegisterDirect<Avatar, string>(nameof(Initials), a => a.Initials);

    public static readonly DirectProperty<Avatar, IImage?> ImageProperty =
        AvaloniaProperty.RegisterDirect<Avatar, IImage?>(nameof(Image), a => a.Image, (a, v) => a.Image = v);

    public static readonly StyledProperty<bool> OpensCardProperty =
        AvaloniaProperty.Register<Avatar, bool>(nameof(OpensCard), defaultValue: true);

    public static readonly StyledProperty<bool> IsLargeProperty =
        AvaloniaProperty.Register<Avatar, bool>(nameof(IsLarge));

    private string _initials = "?";
    private IImage? _image;
    private CancellationTokenSource? _load;
    private bool _onScreen;
    private bool _asked;
    private IAvatarSource? _listening;
    private bool _attached;

    public Avatar()
    {
        EffectiveViewportChanged += OnEffectiveViewportChanged;
        UpdateState();
    }

    public static IAvatarSource? GetSource(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(SourceProperty);
    }

    public static void SetSource(Control control, IAvatarSource? value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(SourceProperty, value);
    }

    /// <summary>Who to show; null shows <c>?</c>.</summary>
    public PersonKey? Person
    {
        get => GetValue(PersonProperty);
        set => SetValue(PersonProperty, value);
    }

    /// <summary>Whether a click opens the person's card (where <see cref="OpensCardHere"/> allows); true by default.</summary>
    public bool OpensCard
    {
        get => GetValue(OpensCardProperty);
        set => SetValue(OpensCardProperty, value);
    }

    /// <summary>
    /// A person's card's avatar: the picture from <see cref="IAvatarSource.GetLargeAsync"/> (the bytes already kept),
    /// the small one meanwhile, and no request ever.
    /// </summary>
    public bool IsLarge
    {
        get => GetValue(IsLargeProperty);
        set => SetValue(IsLargeProperty, value);
    }

    /// <summary>
    /// Whether a click here opens the card: <see cref="OpensCard"/>, a person, and not inside a list row (a
    /// <see cref="ListBoxItem"/>: there the click selects the row).
    /// </summary>
    public bool OpensCardHere => OpensCard && !IsLarge && Person is not null && this.FindAncestorOfType<ListBoxItem>() is null;

    /// <summary>The initials under the picture (<see cref="PersonKey.InitialsOf"/>).</summary>
    public string Initials
    {
        get => _initials;
        private set => SetAndRaise(InitialsProperty, ref _initials, value);
    }

    /// <summary>
    /// The picture once loaded, else null. Set by the avatar itself from <see cref="Source"/>; the gallery sets it
    /// directly to show the loaded state.
    /// </summary>
    public IImage? Image
    {
        get => _image;
        set
        {
            SetAndRaise(ImageProperty, ref _image, value);
            PseudoClasses.Set(":loaded", value is not null);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PersonProperty)
        {
            var before = change.OldValue as PersonKey;
            var after = change.NewValue as PersonKey;
            UpdateState();
            UpdateCursor();
            if (before?.Id != after?.Id || before?.Descriptor != after?.Descriptor || before?.IsGroup != after?.IsGroup)
            {
                Restart();
            }
        }
        else if (change.Property == SourceProperty || change.Property == IsLargeProperty)
        {
            Restart();
        }
        else if (change.Property == OpensCardProperty)
        {
            UpdateCursor();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Listen();
        UpdateCursor();
        if (IsLarge)
        {
            Restart();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerReleased(e);
        if (!e.Handled && e.InitialPressMouseButton == MouseButton.Left && OpensCardHere && Person is { } person
            && new Rect(Bounds.Size).Contains(e.GetPosition(this)))
        {
            PersonCard.Open(this, person);
            e.Handled = true;
        }
    }

    private void UpdateCursor() => Cursor = OpensCardHere ? new Cursor(StandardCursorType.Hand) : null;

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Unlisten();
        Cancel();
        _onScreen = false;
        _asked = false;
    }

    private void UpdateState()
    {
        var person = Person;
        Initials = PersonKey.InitialsOf(person?.Name);
        PseudoClasses.Set(":group", person?.IsGroup == true);
        ToolTip.SetTip(this, string.IsNullOrWhiteSpace(person?.Name) ? null : person.Name);
    }

    // The person with the descriptor the connection learned for them, if they came without one.
    private PersonKey? Resolved()
    {
        var person = Person;
        return person is null ? null : GetSource(this)?.Resolve(person) ?? person;
    }

    // Listens for a descriptor while the avatar is shown and its person has an id and none yet (never a group).
    private void Listen()
    {
        var source = GetSource(this);
        var person = Person;
        var wanted = source is not null && _attached && person is { IsGroup: false }
            && !string.IsNullOrWhiteSpace(person.Id) && Resolved() is { HasPicture: false };
        var next = wanted ? source : null;
        if (ReferenceEquals(next, _listening))
        {
            return;
        }

        Unlisten();
        _listening = next;
        _listening?.DescriptorLearned += OnDescriptorLearned;
    }

    private void Unlisten()
    {
        _listening?.DescriptorLearned -= OnDescriptorLearned;
        _listening = null;
    }

    // Raised on whichever thread read the answer: compared and acted on, on the UI thread.
    private void OnDescriptorLearned(object? sender, string id) => Dispatcher.UIThread.Post(() =>
    {
        if (Person is { } person && Guid.TryParse(person.Id, out var mine) && Guid.TryParse(id, out var learned)
            && mine == learned)
        {
            Restart();
        }
    });

    private void Restart()
    {
        Cancel();
        _asked = false;
        Listen();
        var person = Resolved();
        Image = person is { HasPicture: true } ? GetSource(this)?.Peek(person) : null;
        if (IsLarge)
        {
            _asked = true;
            if (person is { HasPicture: true } && GetSource(this) is { } source && _attached)
            {
                _ = AskLargeAsync(source, person);
            }
        }
        else if (Image is null && _onScreen)
        {
            _ = AskAsync();
        }
    }

    // A card's picture: the large one from the bytes already kept (no request); the small one stays when there are none.
    private async Task AskLargeAsync(IAvatarSource source, PersonKey person)
    {
        var asked = Person;
        var load = new CancellationTokenSource();
        _load = load;
        try
        {
            if (await source.GetLargeAsync(person, load.Token) is { } large && !load.IsCancellationRequested && Equals(Person, asked))
            {
                Image = large;
            }
        }
        catch (OperationCanceledException)
        {
            // Closed before it was decoded.
        }
        finally
        {
            if (ReferenceEquals(_load, load))
            {
                _load = null;
            }

            load.Dispose();
        }
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        var viewport = e.EffectiveViewport;
        _onScreen = viewport.Width > 0 && viewport.Height > 0 && viewport.Intersects(new Rect(Bounds.Size));
        if (_onScreen && !_asked && Image is null && !IsLarge)
        {
            _ = AskAsync();
        }
    }

    private async Task AskAsync()
    {
        var asked = Person;
        var person = Resolved();
        var source = GetSource(this);
        _asked = true;
        if (person is not { HasPicture: true } || source is null)
        {
            return;
        }

        if (source.Peek(person) is { } known)
        {
            Image = known;
            return;
        }

        var load = new CancellationTokenSource();
        _load = load;
        try
        {
            var image = await source.GetAsync(person, load.Token);
            if (!load.IsCancellationRequested && Equals(Person, asked))
            {
                Image = image;
            }
        }
        catch (OperationCanceledException)
        {
            // Scrolled away, recycled for another person or closed: the next showing asks again.
        }
        finally
        {
            if (ReferenceEquals(_load, load))
            {
                _load = null;
            }

            load.Dispose();
        }
    }

    private void Cancel()
    {
        _load?.Cancel();
        _load = null;
    }
}
