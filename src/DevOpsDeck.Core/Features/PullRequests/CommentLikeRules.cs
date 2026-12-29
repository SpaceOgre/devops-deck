using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>When a comment can be liked, and what is said when it cannot or Azure DevOps refuses: the same on the desktop and the phone.</summary>
public static class CommentLikeRules
{
    /// <summary>What a like is called in <see cref="Words"/>.</summary>
    public const string Like = "like";

    /// <summary>What taking it back is called in <see cref="Words"/>.</summary>
    public const string Removal = "like removal";

    /// <summary>What Like and Remove like say while the signed-in user's id is not known.</summary>
    public const string UnknownUser = "Could not tell who you are signed in as, so likes cannot be given or removed yet.";

    /// <summary>
    /// Offered while the pull request is open, the signed-in user is known and, for <paramref name="removes"/> false, has not liked
    /// it (as far as the threads read say), else has. Without the user's id the app cannot tell whether a like is yours, so neither
    /// is offered.
    /// </summary>
    public static ActionAvailability Check(PullRequestSnapshot pr, IReadOnlyList<Shared.People.PersonKey> likes, Guid? me, bool removes)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(likes);
        return PullRequestRules.Closed(pr) is { } closed ? closed
            : me is null ? ActionAvailability.Unavailable(UnknownUser)
            : PullRequestRules.IsLikedBy(likes, me) == removes ? ActionAvailability.Available
            : ActionAvailability.Unavailable(removes ? "You have not liked it." : "You already like it.");
    }

    /// <summary>Why Azure DevOps did not take it, by kind: the server's own message is never shown.</summary>
    /// <param name="ex">What it answered.</param>
    /// <param name="what"><see cref="Like"/> or <see cref="Removal"/>.</param>
    public static string Words(AdoApiException ex, string what)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex.Kind switch
        {
            AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized => $"You do not have permission to {what} comments on this pull request.",
            AdoErrorKind.SignInRequired => $"Azure DevOps asks to sign in again, so the {what} was not sent.",
            AdoErrorKind.NotFound => $"The comment was not found (it may have been deleted), so the {what} was not sent.",
            AdoErrorKind.Network => $"Not known whether the {what} was sent: Azure DevOps did not answer. The comment shows as it is at the next refresh.",
            AdoErrorKind.Server => $"Azure DevOps had a problem with the {what}. The comment shows as it is at the next refresh.",
            // A 503 with Retry-After is throttling too, but may have been processed.
            AdoErrorKind.RateLimited => ex.WriteMayHaveArrived
                ? $"Not known whether the {what} was sent: Azure DevOps asked to slow down. The comment shows as it is at the next refresh."
                : $"Azure DevOps asked to slow down, so the {what} was not sent. Try again in a moment.",
            AdoErrorKind.OtherProject or AdoErrorKind.Unexpected => ex.WriteMayHaveArrived
                ? $"Not known whether the {what} was sent. The comment shows as it is at the next refresh."
                : $"Azure DevOps refused the {what} ({(ex.StatusCode is { } code ? $"HTTP {(int)code}" : "an unexpected answer")}).",
        };
    }
}
