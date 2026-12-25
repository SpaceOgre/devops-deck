using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// Joins a text box of a form in the confirm dialog to the people and items it suggests: while it has the focus, the dialog's
/// one list (<see cref="MentionInput"/>) is this box's.
/// </summary>
public sealed class MentionBox
{
    public static readonly AttachedProperty<TextMentions?> MentionsProperty =
        AvaloniaProperty.RegisterAttached<MentionBox, TextBox, TextMentions?>("Mentions");

    private MentionBox()
    {
    }

    public static TextMentions? GetMentions(TextBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        return box.GetValue(MentionsProperty);
    }

    public static void SetMentions(TextBox box, TextMentions? value)
    {
        ArgumentNullException.ThrowIfNull(box);
        box.SetValue(MentionsProperty, value);
    }
}
