using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Changing an own comment, a long text of a work item or the description of a pull request: what the screen says besides, and what the person decides when it has another text by now.</summary>
internal sealed partial class CommentView
{
    // Whether to remove the person's text is asked, in place of the button.
    private bool _asksToRemove;

    // What stands under the button that saves: the box is as high as without it.
    private readonly List<Control> _beneath = [];

    /// <summary>The text can be typed in, or a new one is written.</summary>
    private bool CanType => _page.Edit is not { CanType: false };

    // Write and Preview are for a text that can go somewhere.
    private bool HasModes => _page.MayHaveBeenSent is null && CanType && !_page.LooksAtTheirs;

    private string SendWords => (_page.Edit is null, _page.IsSending) switch
    {
        (true, true) => "Sending",
        (true, false) => "Comment",
        (false, true) => "Saving",
        (false, false) => "Save",
    };

    private string TitleWords => _page.Edit is null ? _page.Title ?? string.Empty
        : $"{(_page.Screen.Field is null ? "On " : string.Empty)}{_page.Name}{(_page.Title is { } title ? $", {title}" : string.Empty)}";

    // Once there is a text to change; not over a question about it.
    private async Task OpenEditAsync()
    {
        await _page.OpenAsync();
        if (_page.Edit is { CanType: true, Stage: not EditOvertaken } && !_page.IsSending)
        {
            Dispatcher.UIThread.Post(() => _box.Focus(), DispatcherPriority.Background);
        }
    }

    // Between Write and Preview and the box, or null.
    private Control? Says(EditStage stage) => stage switch
    {
        EditBeingRead => Part("edit", [nameof(EditBeingRead)], () => Line($"Reading {_page.Edit!.Words.It}")),
        EditNotRead { Problem: var problem } => Part("edit", [problem], () => Box($"{_page.Edit!.Words.What} could not be read", problem.Text, "Waiting",
            problem.Kind is TroubleKind.TokenRefused or TroubleKind.MissingScope
                ? Ui.Secondary("Paste a new token", Host.App.PasteNewToken)
                : Ui.Secondary("Try again", () => _ = _page.ReadEditAsync()))),
        EditOpen { Note: { } note } => Part("edit", [note], () => Box(note.Title, note.Text, "Waiting")),
        EditOpen => null,
        EditOvertaken overtaken => Part("edit", [overtaken], () => Box(overtaken.Title, overtaken.Text, "Waiting")),
        EditChosen chosen => Part("edit", [chosen], () => Box(chosen.Note.Title, chosen.Note.Text, "Waiting")),
        EditOver { Reason: var reason } => Part("edit", [reason], () => Box("It cannot be changed", reason, "Waiting")),
    };

    // The text there now, whole, and the two ways on. Both lead back to the box: saving is a tap of its own.
    private IReadOnlyList<Control> Theirs(string theirs) =>
    [
        Part("theirs title", [], () => Ui.Text($"What {_page.Edit!.Words.It} says now", bold: true)),
        Part("theirs", [theirs], () =>
        {
            var card = ThreadCard.Card(string.IsNullOrWhiteSpace(theirs)
                ? Ui.Text("Nothing: it is empty.", colour: "Text.Muted")
                : ThreadCard.Markdown(_shell, _session, _page.Mentions, theirs));
            card.Margin = default;
            return card;
        }),
        Part("theirs note", [], () => Ui.Small("Nothing is saved by a choice here. Your text is kept with both.")),
        Part("use theirs", [], () => Whole(Ui.Secondary("Use theirs", () => Decide(_page.UseTheirs)))),
        Part("keep mine", [], () => Whole(Ui.Secondary("Replace theirs with mine", () => Decide(_page.KeepMine)))),
        Part("back to mine", [], () => Whole(Ui.Secondary("Back to my text", () => LookAtTheirs(looks: false)))),
    ];

    // Under the box, in the place of the button that saves.
    private void AddEditEnd(CommentEdit edit, List<Control> parts)
    {
        if (edit.HasEarlier && !_page.IsSending)
        {
            parts.Add(Part("earlier", [], () => Whole(Ui.Secondary("Bring back my text from before", () =>
            {
                TakeText();
                _page.BringBack();
            }))));
        }

        switch (edit.Stage)
        {
            case EditOvertaken:
                if (_page.Screen.Field is not null)
                {
                    parts.Add(Part("whose", [], () => Ui.Small(edit.Words.Note)));
                }

                parts.Add(Part("look at theirs", [], () => Ui.Primary("Look at the new text", () => LookAtTheirs(looks: true))));
                break;
            case EditOver when _page.Text.Length > 0:
                parts.Add(Part("copy", [], () => Ui.Small("Your text is kept, to copy it from here.")));
                break;
        }
    }

    // The last on the screen, so nothing moves when a text is begun. It is asked first: a finger may have meant the button above.
    private void AddRemove(CommentEdit edit, List<Control> parts)
    {
        var from = parts.Count;
        AddRemoveParts(edit, parts);
        _beneath.AddRange(parts.Skip(from));
    }

    private void AddRemoveParts(CommentEdit edit, List<Control> parts)
    {
        _asksToRemove &= edit.HasOwn && !_page.IsSending;
        if (!edit.HasOwn || _page.IsSending)
        {
            return;
        }

        if (!_asksToRemove)
        {
            parts.Add(Part("remove", [], () => Whole(Ui.Secondary("Remove my text", () => AskToRemove(asks: true)))));
            return;
        }

        parts.Add(Part("ask to remove", [], () => Ui.Text($"Remove what you typed? {edit.Words.What} stays as it is in Azure DevOps.")));
        parts.Add(Part("do remove", [], () => Ui.Primary("Remove my text", Remove, isDanger: true)));
        parts.Add(Part("keep", [], () => Whole(Ui.Secondary("Keep it", () => AskToRemove(asks: false)))));
    }

    private void AskToRemove(bool asks)
    {
        TakeText();
        HideKeyboard();
        _asksToRemove = asks;
        Draw();
        Dispatcher.UIThread.Post(_scroll.ScrollToEnd, DispatcherPriority.Background);
    }

    private void LookAtTheirs(bool looks)
    {
        TakeText();
        HideKeyboard();
        _isPreview = false;
        _page.LookAtTheirs(looks);
        _scroll.Offset = default;
    }

    private void Decide(Action decide)
    {
        decide();
        _scroll.Offset = default;
    }

    private static Button Whole(Button button)
    {
        button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        return button;
    }
}
