using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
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

    // For as long as the box has them, not only while it has the focus: its context menu cuts and pastes with the focus itself.
    static MentionBox() => MentionsProperty.Changed.AddClassHandler<TextBox>((box, e) =>
    {
        JoinClipboard(box, null);
        if (e.GetNewValue<TextMentions?>() is { } mentions)
        {
            JoinClipboard(box, mentions.Session);
        }
    });

    private MentionBox()
    {
    }

    private static readonly AttachedProperty<ClipboardOf?> _clipboardProperty =
        AvaloniaProperty.RegisterAttached<MentionBox, TextBox, ClipboardOf?>("Clipboard");

    /// <summary>Tells <paramref name="session"/> what <paramref name="box"/> cuts, copies and pastes, by a key or by its menu; null: no longer.</summary>
    internal static void JoinClipboard(TextBox box, MentionSession? session)
    {
        box.GetValue(_clipboardProperty)?.Leave();
        box.SetValue(_clipboardProperty, session is null ? null : new ClipboardOf(box, session.Draft));
    }

    /// <summary>What is selected in the box, or the caret twice.</summary>
    internal static (int Start, int End) Selection(TextBox box) =>
        box.SelectionStart == box.SelectionEnd
            ? (box.CaretIndex, box.CaretIndex)
            : (Math.Min(box.SelectionStart, box.SelectionEnd), Math.Max(box.SelectionStart, box.SelectionEnd));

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

    private sealed class ClipboardOf
    {
        private readonly TextBox _box;
        private readonly MentionDraft _draft;

        public ClipboardOf(TextBox box, MentionDraft draft)
        {
            (_box, _draft) = (box, draft);
            _box.CopyingToClipboard += OnCopying;
            _box.CuttingToClipboard += OnCutting;
            _box.PastingFromClipboard += OnPasting;
        }

        public void Leave()
        {
            _box.CopyingToClipboard -= OnCopying;
            _box.CuttingToClipboard -= OnCutting;
            _box.PastingFromClipboard -= OnPasting;
        }

        private void OnCopying(object? sender, RoutedEventArgs e)
        {
            var (start, end) = Selection(_box);
            _draft.Copy(start, end);
        }

        private void OnCutting(object? sender, RoutedEventArgs e)
        {
            var (start, end) = Selection(_box);
            _draft.Copy(start, end);
            _draft.Expect(start, end, TextEditKind.Delete);
        }

        private void OnPasting(object? sender, RoutedEventArgs e)
        {
            var (start, end) = Selection(_box);
            _draft.ExpectPaste(start, end);
        }
    }
}
