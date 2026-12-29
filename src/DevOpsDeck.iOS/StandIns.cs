// The linked Markdown renderers make these by name. The desktop's own bring its person card and its tool tips, and the
// Android app's its screens; the trial shows them as words and opens nothing.
using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>A work item or pull request named in a text.</summary>
public sealed class MentionChip : LinkButton
{
    public static readonly StyledProperty<MarkdownMention?> MentionProperty = AvaloniaProperty.Register<MentionChip, MarkdownMention?>(nameof(Mention));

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
            Content = mention.Written;
        }
    }
}

/// <summary>A person in a text: their name.</summary>
public sealed class PersonMention : ContentControl
{
    public static readonly StyledProperty<MarkdownPerson?> PersonProperty = AvaloniaProperty.Register<PersonMention, MarkdownPerson?>(nameof(Person));

    public static readonly StyledProperty<Guid> IdProperty = AvaloniaProperty.Register<PersonMention, Guid>(nameof(Id));

    public PersonMention() => Content = "@unknown user";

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
            Content = Person?.Text ?? "@unknown user";
        }
    }
}
