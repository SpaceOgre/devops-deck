using System.Globalization;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>When a draft can be published, and what is said of it: one for both apps.</summary>
public static class PublishRules
{
    /// <summary>Only on a draft, and only on my own: the author publishes.</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        if (!pr.IsDraft)
        {
            return ActionAvailability.Unavailable("It is already published.");
        }

        return pr.CreatedByMe
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable($"Only the author publishes a draft; {pr.Author} opened this one.");
    }

    /// <summary>The question: <c>Publish !4802?</c></summary>
    public static string Question(int id) => $"Publish !{Number(id)}?";

    /// <summary>What publishing does.</summary>
    public static string Effect(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return $"It is no longer a draft: the required reviewers of {pr.TargetBranch} are added and notified, reviewers can vote, "
            + "and the branch's required checks and policies start to apply (build validation runs).";
    }

    /// <summary>What is said once it is done.</summary>
    public static string Done(int id) => $"Published !{Number(id)}.";

    private static string Number(int id) => id.ToString(CultureInfo.InvariantCulture);
}
