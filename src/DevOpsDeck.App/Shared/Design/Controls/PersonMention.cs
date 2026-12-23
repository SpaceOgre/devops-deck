using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A person mentioned (<c>@&lt;GUID&gt;</c>) in a <see cref="MarkdownView"/>'s text. Known (<see cref="Person"/>): a
/// neutral chip with <c>@Name</c> (no picture: at chip size it could not be made out; the card has it large), the full
/// name as tooltip, the name semibold for the signed-in user (pseudo-class <c>:me</c>). Unknown: <c>@unknown user</c> in
/// muted text with the id as tooltip (pseudo-class <c>:unknown</c>), never the raw id in the line. A button either way:
/// a click, Enter or Space opens the person's <see cref="PersonCard"/> (an unknown person's says so, with the id). It has
/// the focus ring, and its accessible name is the tooltip.
/// </summary>
public class PersonMention : Button
{
    /// <summary>What an unknown person's mention says.</summary>
    public const string UnknownText = "@unknown user";

    public static readonly StyledProperty<MarkdownPerson?> PersonProperty =
        AvaloniaProperty.Register<PersonMention, MarkdownPerson?>(nameof(Person));

    public static readonly StyledProperty<Guid> IdProperty =
        AvaloniaProperty.Register<PersonMention, Guid>(nameof(Id));

    public static readonly DirectProperty<PersonMention, string> TextProperty =
        AvaloniaProperty.RegisterDirect<PersonMention, string>(nameof(Text), o => o.Text);

    private string _text = UnknownText;

    public PersonMention() => Update();

    protected override Type StyleKeyOverride => typeof(PersonMention);

    /// <summary>Who it is; null: unknown.</summary>
    public MarkdownPerson? Person
    {
        get => GetValue(PersonProperty);
        set => SetValue(PersonProperty, value);
    }

    /// <summary>The identity id the mention names (the tooltip of an unknown one).</summary>
    public Guid Id
    {
        get => GetValue(IdProperty);
        set => SetValue(IdProperty, value);
    }

    /// <summary>What the line shows: <c>@Robin Sample</c>, or <see cref="UnknownText"/>.</summary>
    public string Text
    {
        get => _text;
        private set => SetAndRaise(TextProperty, ref _text, value);
    }

    /// <summary>The tooltip and accessible name: the full name, or the unknown person's id.</summary>
    public static string ToolTipOf(MarkdownPerson? person, Guid id) =>
        person?.ToolTip ?? $"Unknown user {id.ToString("D").ToUpperInvariant()}";

    protected override void OnClick()
    {
        base.OnClick();
        PersonCard.Open(this, Person?.Person, Id);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == PersonProperty || change.Property == IdProperty)
        {
            Update();
        }
    }

    private void Update()
    {
        var person = Person;
        Text = person?.Text ?? UnknownText;
        var tip = ToolTipOf(person, Id);
        ToolTip.SetTip(this, tip);
        Avalonia.Automation.AutomationProperties.SetName(this, tip);
        PseudoClasses.Set(":unknown", person is null);
        PseudoClasses.Set(":me", person?.IsMe == true);
    }
}
