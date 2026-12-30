using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>The six reactions of a work item comment, in the order both apps show them.</summary>
public enum ReactionKind
{
    Like,
    Dislike,
    Heart,
    Hooray,
    Smile,
    Confused,
}

/// <summary>One kind of reaction a comment has.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Count">How many gave it (above 0).</param>
/// <param name="IsMine">The signed-in user is one of them.</param>
public sealed record CommentReaction(ReactionKind Kind, int Count, bool IsMine);

/// <summary>What both apps know of reactions: the kinds, their emoji and words, when one may be given, and what a refusal says.</summary>
public static class CommentReactions
{
    /// <summary>The six, in order.</summary>
    public static IReadOnlyList<ReactionKind> Kinds { get; } =
        [ReactionKind.Like, ReactionKind.Dislike, ReactionKind.Heart, ReactionKind.Hooray, ReactionKind.Smile, ReactionKind.Confused];

#pragma warning disable CS8524 // Every kind is named: a new one must be given its emoji, words and type here.
    public static string Emoji(ReactionKind kind) => kind switch
    {
        ReactionKind.Like => "👍",
        ReactionKind.Dislike => "👎",
        ReactionKind.Heart => "❤️",
        ReactionKind.Hooray => "🎉",
        ReactionKind.Smile => "😄",
        ReactionKind.Confused => "😕",
    };

    /// <summary>The words for it, for a tooltip and a screen reader.</summary>
    public static string Name(ReactionKind kind) => kind switch
    {
        ReactionKind.Like => "Thumb up",
        ReactionKind.Dislike => "Thumb down",
        ReactionKind.Heart => "Heart",
        ReactionKind.Hooray => "Party",
        ReactionKind.Smile => "Smile",
        ReactionKind.Confused => "Confused",
    };

    /// <summary>The kind as the address names it.</summary>
    public static string ApiType(ReactionKind kind) => kind switch
    {
        ReactionKind.Like => "like",
        ReactionKind.Dislike => "dislike",
        ReactionKind.Heart => "heart",
        ReactionKind.Hooray => "hooray",
        ReactionKind.Smile => "smile",
        ReactionKind.Confused => "confused",
    };
#pragma warning restore CS8524

    /// <summary>The kind <paramref name="type"/> names, or null for one this app does not know.</summary>
    public static ReactionKind? Parse(string? type)
    {
        foreach (var kind in Kinds)
        {
            if (string.Equals(ApiType(kind), type, StringComparison.OrdinalIgnoreCase))
            {
                return kind;
            }
        }

        return null;
    }

    /// <summary>The reactions Azure DevOps sent, known kinds with a count above 0, in the order of <see cref="Kinds"/>.</summary>
    public static IReadOnlyList<CommentReaction> Map(IReadOnlyList<WorkItemCommentReaction>? sent) =>
        [.. (sent ?? [])
            .Where(r => r is { Count: > 0 })
            .Select(r => Parse(r.Type) is { } kind ? new CommentReaction(kind, r.Count, r.IsCurrentUserEngaged) : null)
            .OfType<CommentReaction>()
            .DistinctBy(r => r.Kind)
            .OrderBy(r => r.Kind)];

    /// <summary>Whether the signed-in user gave <paramref name="kind"/>.</summary>
    public static bool IsMine(IReadOnlyList<CommentReaction> reactions, ReactionKind kind)
    {
        ArgumentNullException.ThrowIfNull(reactions);
        return reactions.Any(r => r.Kind == kind && r.IsMine);
    }

    /// <summary>
    /// <paramref name="reactions"/> with the signed-in user's <paramref name="kind"/> given (<paramref name="give"/>) or taken back,
    /// as they are once Azure DevOps accepted it; unchanged when it is already so.
    /// </summary>
    public static IReadOnlyList<CommentReaction> With(IReadOnlyList<CommentReaction> reactions, ReactionKind kind, bool give)
    {
        ArgumentNullException.ThrowIfNull(reactions);
        if (IsMine(reactions, kind) == give)
        {
            return reactions;
        }

        var now = reactions.FirstOrDefault(r => r.Kind == kind);
        var count = (now?.Count ?? 0) + (give ? 1 : -1);
        var rest = reactions.Where(r => r.Kind != kind);
        return [.. (count > 0 ? rest.Append(new CommentReaction(kind, count, give)) : rest).OrderBy(r => r.Kind)];
    }

    /// <summary>What a screen reader hears of a reaction the comment has: <c>Thumb up, 3, one is yours</c>.</summary>
    public static string Spoken(CommentReaction reaction)
    {
        ArgumentNullException.ThrowIfNull(reaction);
        var count = reaction.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return reaction.IsMine ? $"{Name(reaction.Kind)}, {count}, one is yours" : $"{Name(reaction.Kind)}, {count}";
    }

    /// <summary>
    /// Whether a reaction may be given or taken back on a comment: not on a deleted one, and not on an item that is read-only here
    /// (<paramref name="readOnly"/> says why). Whether the token may is what the app has seen (the caller knows).
    /// </summary>
    public static ActionAvailability Check(bool isDeleted, string? readOnly) =>
        readOnly is not null ? ActionAvailability.Unavailable(readOnly)
        : isDeleted ? ActionAvailability.Unavailable("The comment is deleted.")
        : ActionAvailability.Available;

    /// <summary>What a refused or unanswered reaction says, always in the app's own words.</summary>
    /// <param name="ex">The failure.</param>
    /// <param name="give">It was given (else taken back).</param>
    public static string Refusal(AdoApiException ex, bool give)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var what = give ? "reaction" : "removal of your reaction";
        var later = " The comment shows as it is at the next refresh.";
        return ex.Kind switch
        {
            AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized =>
                $"You may not react to this comment: {ex.SignIn.Lacks(TokenScopes.WorkItems.Label, "your account lacks the permission")}.",
            AdoErrorKind.SignInRequired => $"Azure DevOps asks to sign in again, so the {what} was not sent.",
            AdoErrorKind.NotFound => $"The comment was not found (it may have been deleted), so the {what} was not sent.",
            AdoErrorKind.Network => $"Not known whether the {what} was sent: Azure DevOps did not answer.{later}",
            AdoErrorKind.Server => $"Azure DevOps had a problem with the {what}.{later}",
            AdoErrorKind.RateLimited => ex.WriteMayHaveArrived
                ? $"Not known whether the {what} was sent: Azure DevOps asked to slow down.{later}"
                : $"Azure DevOps asked to slow down, so the {what} was not sent. Try again in a moment.",
            // Said in the client's own words: it names the project the item is in, or that nothing was sent.
            AdoErrorKind.OtherProject => ex.Message,
            AdoErrorKind.Unexpected => ex.WriteMayHaveArrived
                ? $"Not known whether the {what} was sent.{later}"
                : $"Azure DevOps refused the {what} ({(ex.StatusCode is { } code ? $"HTTP {(int)code}" : "an unexpected answer")}).",
        };
    }
}
