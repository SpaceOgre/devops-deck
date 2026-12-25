namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>A message as typed: a chosen person stands as <c>@Name</c>.</summary>
public sealed record DraftText(string Text, IReadOnlyList<DraftMention> Mentions);

/// <summary>What lets a message's dialog keep it on this computer instead of sending it.</summary>
/// <param name="save">
/// Writes it to the disk before it returns, and gives the notice to show; a <see cref="DraftsNotSavedException"/> keeps the
/// dialog open with the text.
/// </param>
public sealed class MessageDraft(Func<DraftText, string> save)
{
    public Func<DraftText, string> Save { get; } = save;

    /// <summary>What the dialog starts with: a draft being edited.</summary>
    public DraftText? Initial { get; init; }

    /// <summary>The dialog edits a draft: its main button saves, and nothing can be sent from it.</summary>
    public bool IsEdit { get; init; }

    /// <summary>
    /// Keeps the text of a message that failed to send, so it is never lost: told what was typed, what was sent and why it
    /// failed; gives what to say after the failure.
    /// </summary>
    public Func<DraftText, string, Exception, string>? Keep { get; init; }

    /// <summary>Told what was sent once Azure DevOps took it: a draft with the same text did not become that comment.</summary>
    public Action<string>? Sent { get; init; }

    /// <summary>Whether the dialog opens again with the text after this failure, so nothing has to be kept.</summary>
    internal Func<Exception, bool>? ComesBack { get; set; }

    /// <summary>What was typed when the dialog was confirmed.</summary>
    internal DraftText? Typed { get; set; }
}
