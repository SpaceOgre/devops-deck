using System.Globalization;
using System.Net;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Edits;

/// <summary>The whole text as Azure DevOps has it now, to the character.</summary>
/// <param name="Text">The source text.</param>
public sealed record TextFound(string Text);

/// <summary>There is no such text any more.</summary>
/// <param name="What">What it was, to begin a sentence with: <c>The comment</c>.</param>
public sealed record TextGone(string What)
{
    public string Reason => $"{What} was deleted, or cannot be read any more.";
}

/// <summary>It is there and cannot be changed here.</summary>
/// <param name="Reason">Why, a whole sentence.</param>
public sealed record TextLocked(string Reason);

/// <summary>Whether it is there and what it says is not known.</summary>
/// <param name="Reason">Why, a whole sentence.</param>
public sealed record TextNotRead(string Reason)
{
    /// <summary>What Azure DevOps answered instead, for an app that says it in words of its own; null when it answered something else.</summary>
    public AdoApiException? Cause { get; init; }
}

/// <summary>What a read of one text for an edit gives. Always a request of its own: a list may hold a cut or older text.</summary>
public union TextRead(TextFound, TextGone, TextLocked, TextNotRead);

/// <summary>Only its beginning, as a list gives it.</summary>
/// <param name="Text">The first characters.</param>
public sealed record TextBeginning(string Text);

/// <summary>The list has no such text.</summary>
public sealed record TextNotListed;

/// <summary>What a list that was read again says of a text: a hint to read it, never the text an edit goes by.</summary>
public union ListedText(TextFound, TextBeginning, TextNotListed);

/// <summary>The text is still the one the edit began with: it can be sent.</summary>
/// <param name="There">It as it is there: its lines may end in another way than when the edit began.</param>
public sealed record EditCanGo(string There);

/// <summary>The text there says what the edit says already: nothing is left to send.</summary>
public sealed record EditIsThere;

/// <summary>Somebody changed the text since: nothing is sent.</summary>
/// <param name="Theirs">What it says now.</param>
public sealed record EditIsBehind(string Theirs);

/// <summary>What a read right before the send says about an edit.</summary>
public union EditCheck(EditCanGo, EditIsThere, EditIsBehind, TextGone, TextLocked, TextNotRead);

/// <summary>
/// The rule that nobody's text is overwritten: comments and descriptions have no version that Azure DevOps tests, so what is
/// there is read right before the send and compared with what the edit began with.
/// </summary>
public static class EditRules
{
    /// <summary>The most characters a pull request's description can have.</summary>
    public const int MaxDescription = 4000;

    /// <summary>How much of a limit a text takes: <c>3,950 of 4,000 characters</c>.</summary>
    public static string LengthText(int length, int max) => $"{Number(length)} of {Number(max)} characters";

    /// <summary>Why a text cannot be sent for its length, a whole sentence; null when it can.</summary>
    public static string? TooLong(int length, int max) => length > max ? $"It is {Number(length)} characters long and can have {Number(max)}." : null;

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>What saving a comment does besides.</summary>
    public const string CommentNote = "Azure DevOps shows that it was edited.";

    /// <summary>Why another person's comment, or one whose author is not known, is not edited.</summary>
    public const string NotYours = "Only your own comments can be edited here.";

    /// <summary>
    /// The way lines end is no difference: two texts that look the same are never shown as a change by somebody else. The person's own
    /// text is there too when only white space at its end differs, which Azure DevOps may not keep.
    /// </summary>
    /// <param name="now">The read.</param>
    /// <param name="began">The text the edit began with, as it was read.</param>
    /// <param name="mine">The text to send.</param>
    public static EditCheck Compare(TextRead now, string began, string mine) => now switch
    {
        TextFound found when LineBreaks.AreSame(found.Text, began) => new EditCanGo(found.Text),
        TextFound found when SaysTheSame(found.Text, mine) && !SaysTheSame(mine, began) => new EditIsThere(),
        TextFound found => new EditIsBehind(found.Text),
        TextGone gone => gone,
        TextLocked locked => locked,
        TextNotRead unread => unread,
    };

    /// <summary>Whether two texts differ in nothing but the way lines end and white space at the very end: nobody sees that, and it is nothing to save.</summary>
    public static bool SaysTheSame(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return LineBreaks.AreSame(a.TrimEnd(), b.TrimEnd());
    }

    /// <summary>Whether the text of an answer is another than the one that was sent. White space at the ends is none.</summary>
    public static bool IsAnother(string answered, string sent)
    {
        ArgumentNullException.ThrowIfNull(answered);
        ArgumentNullException.ThrowIfNull(sent);
        return !LineBreaks.AreSame(answered.Trim(), sent.Trim());
    }

    /// <summary>Runs one read; a failure is an answer like the others.</summary>
    /// <param name="what">What is read, to begin a sentence with: <c>The comment</c>.</param>
    /// <param name="read">Reads it.</param>
    public static async Task<TextRead> ReadAsync(string what, Func<Task<TextRead>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            return await read();
        }
        catch (AdoApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return new TextGone(what);
        }
        catch (AdoApiException ex)
        {
            return new TextNotRead(ex.Message) { Cause = ex };
        }
    }
}
