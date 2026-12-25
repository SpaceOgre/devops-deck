using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// What is asked when a page is not as the text was written from: somebody else changed or deleted it, or a save without an answer may
/// have been there. Nothing is sent by an answer: a save, which asks again, comes after it.
/// </summary>
internal sealed class WikiSettling(WikiEditing owner, AppServices services, WikiPages pages)
{
    /// <summary>A new page was sent without an answer, and is not there: whether it is made again is asked.</summary>
    public async Task MakeAgainAsync(WikiEditor editor)
    {
        editor.Note = WikiOpening.MaybeSentNote;
        var outcome = await owner.AskAsync(ActionRequest.ForQuestion(
            "Your page may have been there",
            "Azure DevOps did not say whether a save of yours made it, and it is not there now. It may never have arrived, or somebody may have deleted it. Your text is still here.",
            editor.Title,
            "Make it again…") with
        { CancelText = "Keep writing", Name = "wiki-page-made-or-not" });
        if (outcome == ActionOutcome.Sent && ReferenceEquals(editor, owner.Editor))
        {
            editor.Note = null;
            editor.NotSent();
            await owner.SaveCoreAsync();
        }
    }

    /// <summary>The page, or its wiki, is gone: the text can go on another page.</summary>
    public async Task ElsewhereAsync(WikiEditor editor, WikiEditorNote note, string title, string why)
    {
        editor.Note = note;
        var outcome = await owner.AskAsync(ActionRequest.ForQuestion(
            title, $"{why} Your text is still here, and can go on another page.", editor.Title, "Put it on another page…") with
        { CancelText = "Keep writing", Name = "wiki-page-gone" });
        if (outcome == ActionOutcome.Sent && ReferenceEquals(editor, owner.Editor))
        {
            await owner.AskElsewhereAsync(editor);
        }
    }

    /// <summary>The page has another text than the one mine was written from, or a save without an answer may have been there.</summary>
    public async Task SettleAsync(WikiEditor editor, WikiChangedMeanwhile changed)
    {
        pages.Forget(editor.Place, editor.Page.Path);
        var change = await pages.LastChangeAsync(editor.Place, editor.Page with { File = WikiPageNames.FileOf(editor.Place.Wiki, editor.Page.Path) }, CancellationToken.None);
        var who = change?.Author ?? "Somebody else";
        var saved = change is null ? $"{who} saved it." : $"{who} saved it {TimeText.Ago(change.At, services.Time.GetUtcNow())}.";

        // The text from before a save without an answer: mine never arrived, or they took it out again.
        var isAsBefore = changed.MayHoldMine && !editor.IsNew && changed.Content == editor.Draft.Base;
        while (await MergeAsync(editor, changed) is { } both)
        {
            if (await (isAsBefore ? AskAgainAsync(editor, changed, both, who, change is null ? string.Empty : $" {saved}") : AskAboutAsync(editor, changed, both, who, saved)))
            {
                return;
            }
        }
    }

    // The text of this moment with theirs: what is typed while they are compared is compared too. Null: the page was closed.
    private async Task<Together?> MergeAsync(WikiEditor editor, WikiChangedMeanwhile changed)
    {
        while (ReferenceEquals(editor, owner.Editor))
        {
            var (mine, before) = (editor.Text, editor.Draft.Base);
            var both = await Task.Run(() =>
            {
                var (was, theirs) = (WikiContent.ToType(before), WikiContent.ToType(changed.Content));
                var merge = LineMerge.Of(was, WikiContent.ToType(mine), theirs);
                return new Together(mine, changed.MayHoldMine ? merge.WithMineInDoubt() : merge, TextChanges.Between(was, theirs));
            });
            if (ReferenceEquals(editor, owner.Editor) && editor.Text == mine)
            {
                return both;
            }
        }

        return null;
    }

    private async Task<bool> AskAgainAsync(WikiEditor editor, WikiChangedMeanwhile changed, Together both, string who, string saved)
    {
        editor.Note = WikiOpening.MaybeSentNote;
        var form = new WikiChangesForm(
            editor.Title,
            "What your text would change",
            editor.Changes(),
            "Your last save may never have arrived. Or it was there, and somebody took it out again: then saving puts it back over what they did.");
        var compares = false;
        var outcome = await owner.AskAsync(ActionRequest.ForForm(
            "Your last save may have been there",
            $"Azure DevOps did not say whether it arrived, and the page has the text from before it.{saved} Your text is still here.",
            form,
            "Save it again…") with
        {
            IsQuestion = true,
            CancelText = "Keep writing",
            Name = "wiki-page-as-before",
            Offer = new ActionOffer("Choose for each change", () =>
            {
                compares = true;
                services.Actions.Cancel();
                return Task.CompletedTask;
            }),
        });
        if (!ReferenceEquals(editor, owner.Editor))
        {
            return true;
        }

        if (compares)
        {
            return await CompareAsync(editor, changed, both, who);
        }

        if (outcome == ActionOutcome.Sent)
        {
            editor.GoOnFrom(changed.Content, changed.Version, editor.Text);
            editor.Note = null;
            await owner.SaveCoreAsync();
        }

        return true;
    }

    // False: the text is another than the one that was asked about, so it is asked again.
    private async Task<bool> AskAboutAsync(WikiEditor editor, WikiChangedMeanwhile changed, Together both, string who, string saved)
    {
        var isNew = editor.IsNew;

        // After a save without an answer nothing tells whether they wrote over it, so nothing is put together by itself.
        var isClean = both.Merge.IsClean && !changed.MayHoldMine;
        var title = !isNew ? "Someone changed the page while you wrote"
            : changed.MayHoldMine ? "The page has another text than yours"
            : "Someone made this page while you wrote";
        var safe = changed.MayHoldMine
            ? "Azure DevOps did not say whether yours was saved before that. Your text is still here."
            : "Yours was not saved, and your text is still here.";
        editor.Note = new WikiEditorNote(title, $"{safe} Save to compare the two.");
        var form = new WikiChangesForm(
            editor.Title,
            isNew ? $"Written by {who}" : $"Changed by {who}",
            both.Theirs,
            isNew ? "Their page is not overwritten: yours can be another page, or the two can be put together."
                : changed.MayHoldMine ? $"Yours may have been there, and {who} may have taken it out again. So you choose for each of your changes."
                : isClean ? $"Your changes and {who}'s are in different places, so both can be kept."
                : $"You and {who} changed the same place, so you choose what to keep.");

        var compares = false;
        var outcome = await owner.AskAsync(ActionRequest.ForForm(title, $"{saved} {safe}", form, isNew ? "Save as another page…" : isClean ? "Put mine into the new version" : "Compare both") with
        {
            IsQuestion = true,
            CancelText = "Keep writing",
            Name = "wiki-page-changed",
            Offer = !isNew && !isClean ? null : new ActionOffer("Compare both", () =>
            {
                compares = true;
                services.Actions.Cancel();
                return Task.CompletedTask;
            }),
        });
        if (!ReferenceEquals(editor, owner.Editor))
        {
            return true;
        }

        if (compares || (outcome == ActionOutcome.Sent && !isNew && !isClean))
        {
            return await CompareAsync(editor, changed, both, who);
        }

        if (outcome != ActionOutcome.Sent)
        {
            return true;
        }

        if (isNew)
        {
            await owner.AskElsewhereAsync(editor);
            return true;
        }

        return both.Merge.Clean() is not { } text || PutTogether(editor, changed, both, text);
    }

    private async Task<bool> CompareAsync(WikiEditor editor, WikiChangedMeanwhile changed, Together both, string who)
    {
        var form = new WikiCompareForm(editor.Title, both.Merge, who);
        var how = changed.MayHoldMine
            ? "Choose for each of your changes. What only they changed is kept."
            : "Where only one of you changed something, that is kept. Where you both did, choose.";
        var outcome = await owner.AskAsync(ActionRequest.ForForm(
            "Compare both", $"{how} Nothing is sent: you see the text before you save it.", form, "Put them together") with
        {
            Offer = new ActionOffer("Copy my text", async () =>
            {
                if (await services.Clipboard.SetTextAsync(both.Mine))
                {
                    services.Actions.ReportSuccess("Copied your text.");
                }
                else
                {
                    services.Actions.ReportFailure("Your text could not be copied.");
                }
            })
            {
                Heading = "Keep theirs takes your lines out",
                Line = "They are then deleted from your text, on this computer too, and there is no Undo. Copy your text first if you may want them.",
            },
            IsQuestion = true,
            CancelText = "Keep writing",
            Name = "wiki-compare",
        });
        return outcome != ActionOutcome.Sent || !ReferenceEquals(editor, owner.Editor) || PutTogether(editor, changed, both, form.Text);
    }

    // The next save names the version this text was put together with, so a third one is noticed too. False: something else is
    // written there than what was put together, and it is not replaced.
    private static bool PutTogether(WikiEditor editor, WikiChangedMeanwhile changed, Together both, string text)
    {
        if (editor.Text != both.Mine)
        {
            return false;
        }

        editor.GoOnFrom(changed.Content, changed.Version, text);
        editor.Note = new WikiEditorNote("The two are put together", "Look the text over, then save it.");
        return true;
    }

    // My text as it was compared, the two together, and what they changed.
    private sealed record Together(string Mine, LineMerge Merge, TextChanges Theirs);
}
