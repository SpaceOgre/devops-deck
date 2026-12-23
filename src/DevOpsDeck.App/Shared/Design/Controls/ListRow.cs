using Avalonia;
using Avalonia.Controls.Primitives;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The content of one 32 px list row: a leading status icon (and, with <see cref="Person"/>, their 20 px avatar), the
/// title, a monospace id, trailing metadata and
/// any trailing content (usually badges). Hover, selection and focus come from the list item around it.
/// </summary>
public class ListRow : TemplatedControl
{
    public static readonly StyledProperty<StatusKind> StatusProperty =
        AvaloniaProperty.Register<ListRow, StatusKind>(nameof(Status));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(Title));

    public static readonly StyledProperty<string?> IdentifierProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(Identifier));

    public static readonly StyledProperty<string?> MetadataProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(Metadata));

    public static readonly StyledProperty<object?> TrailingProperty =
        AvaloniaProperty.Register<ListRow, object?>(nameof(Trailing));

    public static readonly StyledProperty<PersonKey?> PersonProperty =
        AvaloniaProperty.Register<ListRow, PersonKey?>(nameof(Person));

    /// <summary>The person the row is about (a reviewer): their avatar after the status icon; none when null.</summary>
    public PersonKey? Person
    {
        get => GetValue(PersonProperty);
        set => SetValue(PersonProperty, value);
    }

    public StatusKind Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The id, branch or version, shown in monospace (<c>!4821</c>, <c>#10342</c>, <c>20261214.3</c>).</summary>
    public string? Identifier
    {
        get => GetValue(IdentifierProperty);
        set => SetValue(IdentifierProperty, value);
    }

    /// <summary>Short secondary text such as an author or an age (<c>2h</c>).</summary>
    public string? Metadata
    {
        get => GetValue(MetadataProperty);
        set => SetValue(MetadataProperty, value);
    }

    public object? Trailing
    {
        get => GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }
}
