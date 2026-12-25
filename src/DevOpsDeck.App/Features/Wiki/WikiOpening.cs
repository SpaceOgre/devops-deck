using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>The page opens with this text.</summary>
internal sealed record WikiReady(WikiDraft Draft, WikiEditorNote? Note);

/// <summary>It does not open.</summary>
internal sealed record WikiRefused(string Why);

/// <summary>A new page does not open: there is one with that title already.</summary>
internal sealed record WikiTaken(string Why);

/// <summary>What becomes of a page that is opened to be written in: from the text kept here and the page as it is now.</summary>
internal union WikiOpening(WikiReady, WikiRefused, WikiTaken)
{
    /// <summary>A text kept here that cannot be shown is said, never passed over as if there had been none.</summary>
    public static WikiEditorNote? WithProblem(WikiEditorNote? note, string? problem) =>
        problem is null ? note
        : note is null ? new WikiEditorNote("A text of yours is not shown here", problem)
        : note with { Detail = $"{note.Detail} {problem}" };

    /// <summary>The text of a wiki that is not shown: there is no page to look at.</summary>
    public static WikiOpening OfNotShown(ConnectionWikiDrafts drafts, WikiDraftKey key, WikiEditorNote why) =>
        drafts.Find(key) is { } kept ? new WikiReady(kept, why) : new WikiRefused(why.Title + ".");

    /// <summary>What the editor starts with: the text kept here before the page's own, unless the page already says it.</summary>
    public static WikiOpening Of(ConnectionWikiDrafts drafts, WikiDraftKey key, WikiNow now, string? newText)
    {
        var kept = drafts.Find(key);
        if (kept is not null && now is WikiThere same && WikiContent.AreSame(same.Content, kept.Text) && kept.Pictures.Count == 0)
        {
            drafts.Remove(key);
            kept = null;
        }

        return now switch
        {
            WikiThere when newText is not null => new WikiTaken($"There is a page {key.Path[(key.Path.LastIndexOf('/') + 1)..]} there already. Nothing was changed."),
            WikiThere { Version: null } when kept is null =>
                new WikiRefused("Azure DevOps did not say which version of the page this is. Without it a save could overwrite somebody's work, so the page cannot be edited here."),
            WikiThere there when kept is null => new WikiReady(new WikiDraft { Page = key, Base = there.Content, Version = there.Version, Text = WikiContent.ToType(there.Content) }, null),
            WikiThere there when kept.Sent is { } sent && WikiContent.AreSame(there.Content, sent) =>
                new WikiReady(kept with { IsNew = false, Base = there.Content, Version = there.Version, Sent = null }, null),
            WikiThere there when !kept.IsNew && there.Content == kept.Base => kept.Sent is null
                ? new WikiReady(kept with { Version = there.Version ?? kept.Version }, null)
                : new WikiReady(kept, MaybeSentNote),
            WikiThere => new WikiReady(kept, new WikiEditorNote(
                kept.IsNew ? "Someone made this page meanwhile" : "The page was changed after you wrote this",
                "This is your text. Saving compares the two first: nothing of either is overwritten.")),
            WikiMissing when kept is { IsNew: false } => new WikiReady(kept, GoneNote),
            WikiMissing when kept is not null => new WikiReady(kept, kept.Sent is null ? null : MaybeSentNote),
            WikiMissing when newText is not null => new WikiReady(new WikiDraft { Page = key, IsNew = true, Base = string.Empty, Text = newText }, null),
            WikiMissing => new WikiRefused("The page is no longer in the wiki."),
            WikiUnread unread when kept is not null => new WikiReady(kept, new WikiEditorNote(
                "The page could not be read now", $"This is the text you wrote before. {unread.Error.Message}")),
            WikiUnread unread => new WikiRefused($"The page could not be opened. {unread.Error.Message}"),
        };
    }

    public static WikiEditorNote GoneNote { get; } =
        new("This page is no longer in the wiki", "Somebody moved, renamed or deleted it. Your text is still here: Save lets you put it on another page.");

    /// <summary>What was sent has no answer, and the page is as it was before it: that proves nothing, so a save asks.</summary>
    public static WikiEditorNote MaybeSentNote { get; } =
        new("It is not known whether your last save arrived", "Azure DevOps did not answer it, and the wiki does not have your text now. Somebody may have taken it out again. Save asks before anything is sent.");
}
