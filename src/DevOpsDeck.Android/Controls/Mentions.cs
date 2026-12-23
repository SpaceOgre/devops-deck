using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.PhoneUi.Controls;

// The linked Markdown renderers make these by name. The desktop's own bring its person card and its tool tips, which a
// phone has no use for.
namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>A work item or pull request in a text (<c>#4102</c>, <c>!4817</c>): its number and title, and a tap opens it.</summary>
public sealed class MentionChip : LinkButton
{
    public static readonly StyledProperty<MarkdownMention?> MentionProperty = AvaloniaProperty.Register<MentionChip, MarkdownMention?>(nameof(Mention));

    public MentionChip()
    {
        Background = Brushes.Transparent;
        BorderThickness = default;
        Padding = default;
        MinHeight = 0;
    }

    protected override Type StyleKeyOverride => typeof(Button);

    public MarkdownMention? Mention
    {
        get => GetValue(MentionProperty);
        set => SetValue(MentionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == MentionProperty && Mention is { } mention)
        {
            Content = Ui.Text($"{mention.Written} {mention.Title}", colour: "Text.Accent");
            AutomationProperties.SetName(this, mention.ToolTip);
        }
    }
}

/// <summary>A person in a text: their name.</summary>
public sealed class PersonMention : ContentControl
{
    public static readonly StyledProperty<MarkdownPerson?> PersonProperty = AvaloniaProperty.Register<PersonMention, MarkdownPerson?>(nameof(Person));

    public static readonly StyledProperty<Guid> IdProperty = AvaloniaProperty.Register<PersonMention, Guid>(nameof(Id));

    public PersonMention() => Write();

    protected override Type StyleKeyOverride => typeof(ContentControl);

    public MarkdownPerson? Person
    {
        get => GetValue(PersonProperty);
        set => SetValue(PersonProperty, value);
    }

    public Guid Id
    {
        get => GetValue(IdProperty);
        set => SetValue(IdProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == PersonProperty)
        {
            Write();
        }
    }

    private void Write() => Content = Ui.Text(Person?.Text ?? "@unknown user", colour: "Text.Accent", bold: Person?.IsMe == true);
}

/// <summary>A command from an action.</summary>
internal sealed class Run<T>(Action<T> run) : ICommand
    where T : class
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => parameter is T;

    public void Execute(object? parameter)
    {
        if (parameter is T value)
        {
            run(value);
        }
    }
}
