using Avalonia;
using Avalonia.Controls.Primitives;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A detail pane's description: a "Description" header, then the text as plain, selectable text (never rendered as
/// Markdown or HTML), or "No description." when there is none. <see cref="Note"/> is a muted line under a description,
/// such as what plain text leaves out.
/// </summary>
public class DescriptionBlock : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<DescriptionBlock, string?>(nameof(Text));

    public static readonly StyledProperty<string?> NoteProperty =
        AvaloniaProperty.Register<DescriptionBlock, string?>(nameof(Note));

    public static readonly DirectProperty<DescriptionBlock, bool> HasTextProperty =
        AvaloniaProperty.RegisterDirect<DescriptionBlock, bool>(nameof(HasText), o => o.HasText);

    public static readonly DirectProperty<DescriptionBlock, bool> IsEmptyProperty =
        AvaloniaProperty.RegisterDirect<DescriptionBlock, bool>(nameof(IsEmpty), o => o.IsEmpty);

    public static readonly DirectProperty<DescriptionBlock, bool> HasNoteProperty =
        AvaloniaProperty.RegisterDirect<DescriptionBlock, bool>(nameof(HasNote), o => o.HasNote);

    private bool _hasText;
    private bool _hasNote;

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Note
    {
        get => GetValue(NoteProperty);
        set => SetValue(NoteProperty, value);
    }

    /// <summary>Whether there is a description (not only white space).</summary>
    public bool HasText
    {
        get => _hasText;
        private set
        {
            var wasEmpty = IsEmpty;
            SetAndRaise(HasTextProperty, ref _hasText, value);
            RaisePropertyChanged(IsEmptyProperty, wasEmpty, IsEmpty);
        }
    }

    public bool IsEmpty => !_hasText;

    /// <summary>Whether the note shows: there is a description and a note.</summary>
    public bool HasNote
    {
        get => _hasNote;
        private set => SetAndRaise(HasNoteProperty, ref _hasNote, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == NoteProperty)
        {
            HasText = !string.IsNullOrWhiteSpace(Text);
            HasNote = HasText && !string.IsNullOrEmpty(Note);
        }
    }
}
