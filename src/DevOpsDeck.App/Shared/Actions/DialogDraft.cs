using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// "Save as draft" of the dialog <see cref="ActionPipeline"/> shows (<see cref="ActionComment.Draft"/>). Saving ends the
/// dialog as Cancel does, so nothing is sent; when the disk does not take it, the dialog stays open with the text and says why.
/// </summary>
public sealed partial class DialogDraft : ObservableObject
{
    private readonly ActionPipeline _pipeline;
    private MessageDraft? _draft;

    internal DialogDraft(ActionPipeline pipeline)
    {
        _pipeline = pipeline;
        _pipeline.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActionPipeline.Comment))
            {
                SaveCommand.NotifyCanExecuteChanged();
            }
        };
    }

    /// <summary>The dialog has the button beside its main one (a draft being edited has only the main one).</summary>
    public bool IsOffered => _draft is { IsEdit: false };

    /// <summary>Said in the dialog of a message that can be a draft: nobody else sees it, nor another computer.</summary>
    public string? Note => _draft is null ? null : "A draft stays on this computer";

    /// <summary>Why the last try to save failed; shown as the dialog's warning.</summary>
    public string? Problem { get; private set; }

    /// <summary>The dialog a save closed, until it has ended (a scripted action after it waits for that).</summary>
    internal Task? Ending { get; private set; }

    /// <summary>The dialog open last was closed by saving it.</summary>
    internal bool WasSaved { get; private set; }

    /// <summary>What was typed when the dialog was last confirmed.</summary>
    internal DraftText? LastConfirmed { get; private set; }

    private bool CanSave => _draft is not null && _pipeline.IsConfirming && !string.IsNullOrWhiteSpace(_pipeline.Comment);

    /// <summary>Keeps the message on this computer and closes the dialog (Ctrl+S).</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    public void Save() => TrySave();

    /// <summary><see cref="Save"/>; false when there is nothing to save, no draft to save it as, or the disk did not take it.</summary>
    internal bool TrySave()
    {
        if (!CanSave)
        {
            return false;
        }

        if (_pipeline.Imaging.Images is { IsAdding: true })
        {
            Say("An image is still being read, so the text is not saved yet. Try again in a moment.");
            return false;
        }

        if (_pipeline.Imaging.Images is { ToUpload.Count: > 0 })
        {
            Say("A draft cannot hold images yet, so it is not saved. Send the comment, or remove the images first.");
            return false;
        }

        try
        {
            var notice = _draft!.Save(_pipeline.Imaging.WithAddresses(Typed()));
            WasSaved = true;
            Ending = _pipeline.LastRun;
            _pipeline.Cancel();
            _pipeline.ReportSuccess(notice);
            return true;
        }
        catch (DraftsNotSavedException ex)
        {
            Say(ex.Message);
            return false;
        }
    }

    /// <summary>Shows <paramref name="problem"/> as the dialog's warning; null takes it away.</summary>
    internal void Say(string? problem)
    {
        if (Problem != problem)
        {
            Problem = problem;
            _pipeline.WarningChanged();
        }
    }

    /// <summary>A dialog opens: <paramref name="again"/>, when it opens again with its text, else its draft's text, if it edits one, with the people chosen in it.</summary>
    internal void Open(MessageDraft? draft, DraftText? again)
    {
        _draft = draft;
        WasSaved = false;
        Problem = null;
        if ((again ?? draft?.Initial) is { } initial)
        {
            _pipeline.Comment = initial.Text;
            foreach (var mention in initial.Mentions)
            {
                _pipeline.Mentions?.Draft.Mark(mention.Start, mention.Id, mention.Name);
            }
        }

        OnPropertyChanged(string.Empty);
        SaveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The main button was pressed: true when it saved (or could not), so nothing is sent.</summary>
    internal bool Confirmed()
    {
        LastConfirmed = Typed();
        _draft?.Typed = LastConfirmed;
        if (_draft is not { IsEdit: true })
        {
            return false;
        }

        Save();
        return true;
    }

    /// <summary>What is typed now, with the people chosen in it.</summary>
    internal DraftText Typed() => new(
        _pipeline.Comment,
        [.. (_pipeline.Mentions?.Draft.Ranges ?? []).Select(m => new DraftMention(m.Start, m.Id, m.Name))]);
}
