using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Edits;

namespace DevOpsDeck.Phone.Writing;

/// <summary>How a text that is changed is called.</summary>
/// <param name="What">To begin a sentence with: <c>The comment</c>.</param>
/// <param name="Title">Over the box: <c>Edit your comment</c>.</param>
/// <param name="Mine">The person's change of it, in a sentence: <c>your comment on 4101</c>.</param>
/// <param name="Change">The change that did not go through: <c>Your change of a comment on 4101</c>.</param>
/// <param name="Note">What saving it does besides, a whole sentence.</param>
public sealed record EditWords(string What, string Title, string Mine, string Change, string Note)
{
    /// <summary>In a sentence: <c>the comment</c>.</summary>
    public string It { get; } = $"t{What[1..]}";

    /// <summary>What it is a text of, in a sentence.</summary>
    public string Item { get; init; } = "the work item";
}

/// <summary>A text in Azure DevOps that the person changes: its reads, and the one request that changes it.</summary>
internal interface IEditedText
{
    EditWords Words { get; }

    /// <summary>Who gave it the text that was read last, when that is known; null when it is not, and for the person.</summary>
    string? ChangedBy { get; }

    /// <summary>The last read found a newer version than the one the last change was for. Never so for a text without versions.</summary>
    bool IsNewerThanSent { get; }

    /// <summary>The most characters it can have; null when Azure DevOps does not say one.</summary>
    int? MaxLength => null;

    /// <summary>How many characters the address of an image will have in it; asked only where there is a <see cref="MaxLength"/>.</summary>
    int AddressLengthOf(string image) => 0;

    /// <summary>The text, whole, as it is now.</summary>
    Task<TextRead> ReadAsync();

    /// <summary>The same right before a send, after what else has to be known for one.</summary>
    Task<TextRead> ReadToSendAsync();

    /// <summary>Changes it, once, after <see cref="ReadToSendAsync"/>.</summary>
    Task<CommentChange> SendAsync(string text);

    /// <summary>Why it could not be read, in the phone's words: never an address or a server's text.</summary>
    Trouble TroubleOf(TextNotRead unread);

    /// <summary>One read. Whatever it meets is an answer: that must be told and not end in nothing, also after a save without an answer.</summary>
    static async Task<TextRead> Read(Func<Task<TextRead>> read)
    {
        try
        {
            return await read();
        }
#pragma warning disable CA1031 // See above.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new TextNotRead("Azure DevOps gave an answer the app does not know.");
        }
    }
}

/// <summary>
/// One long text of a work item. Unlike a comment it has a version: the change tests the revision of the read right before it, so
/// Azure DevOps refuses one that comes after somebody else's, whatever they changed (<see cref="WorkItemLongText"/>).
/// </summary>
/// <param name="connection">The connection, which knows who is signed in.</param>
/// <param name="send">Sends the change.</param>
/// <param name="id">The work item.</param>
/// <param name="field">The text's field.</param>
/// <param name="time">The clock.</param>
internal sealed class LongText(ActiveConnection connection, SendStep send, int id, string field, TimeProvider time) : IEditedText
{
    private (int Rev, string Text)? _last;
    private int _tested;

    public EditWords Words { get; } = WordsOf(id, field);

    public string? ChangedBy { get; private set; }

    public bool IsNewerThanSent => _last?.Rev > _tested;

    public Task<TextRead> ReadAsync() => IEditedText.Read(() => EditRules.ReadAsync("The work item", async () =>
    {
        // A name is said only of somebody else: a screen that a start brings back can be the first that asks who is signed in.
        _ = await connection.GetUserIdAsync();
        var read = await WorkItemLongText.ReadAsync(connection, id, field, CancellationToken.None);
        if (read.Text is TextFound { Text: var text })
        {
            // Of several revisions it is not known which one changed this text.
            ChangedBy = _last is not { } last ? null
                : !EditRules.SaysTheSame(last.Text, text) ? read.Rev == last.Rev + 1 ? read.ChangedBy : null
                : ChangedBy;
            _last = (read.Rev, text);
        }

        return read.Text;
    }));

    public Task<TextRead> ReadToSendAsync() => ReadAsync();

    public Task<CommentChange> SendAsync(string text)
    {
        _tested = _last!.Value.Rev;
        return send.ChangeLongTextAsync(id, _tested, field, text);
    }

    public Trouble TroubleOf(TextNotRead unread) => unread.Cause is { } cause ? Trouble.Of(cause, ReadSubject.WorkItem, time) : new Trouble(TroubleKind.Other, unread.Reason);

    private static EditWords WordsOf(int id, string field)
    {
        var name = (WorkItemLongText.TitleOf(field) ?? "Text").ToLowerInvariant();
        return new EditWords("The text", $"Edit {name}", $"the {name} of {id}", $"Your change of the {name} of {id}", "The text is the whole team's.");
    }
}
