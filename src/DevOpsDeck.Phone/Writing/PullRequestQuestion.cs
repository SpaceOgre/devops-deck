using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>One write to one pull request, as the person is asked about it: everything they are told before they say yes.</summary>
/// <typeparam name="TChange">What is written.</typeparam>
public abstract class PullRequestQuestion<TChange>
    where TChange : struct, Enum
{
    private protected PullRequestQuestion(PullRequestPage page, string commit, PullRequestSnapshot pullRequest, TChange change) =>
        (Page, Commit, PullRequest, Change) = (page, commit, pullRequest, change);

    /// <summary><c>Approve !4830?</c></summary>
    public abstract string Title { get; }

    /// <summary>The button.</summary>
    public abstract string Confirm { get; }

    /// <summary>The button that sends nothing.</summary>
    public virtual string Decline => "Cancel";

    /// <summary>Everything is chosen that it leaves open: until then nothing can be sent.</summary>
    public virtual bool IsReady => true;

    /// <summary>Android asks who it is first.</summary>
    public abstract bool AsksWho { get; }

    /// <summary>What Android's own question names.</summary>
    public abstract string PromptTitle { get; }

    /// <summary>What that is about.</summary>
    public virtual string PromptText => PullRequest.Title;

    /// <summary>The pull request's title.</summary>
    public string Subject => PullRequest.Title;

    /// <summary>Why nothing came of the last try, while the sheet stays; else null.</summary>
    public string? Problem { get; internal set; }

    internal TChange Change { get; }

    internal PullRequestPage Page { get; }

    /// <summary>The pull request as they are told of it.</summary>
    internal PullRequestSnapshot PullRequest { get; }

    /// <summary>The commit they were shown.</summary>
    internal string Commit { get; }

    /// <summary><c>You have</c> or <c>Noor Sample has</c>, before "set auto-complete"; null when nobody has.</summary>
    internal static string? AutoCompleteBy(PullRequestSnapshot pr, Guid? me) => pr.AutoCompleteSetBy is not { } name ? null
        : me is { } id && PersonKey.IsSame(pr.AutoCompleteSetById, id) ? "You have" : $"{name} has";
}

/// <summary>A write that was not sent, or not asked about, as the pull request is not as it was shown any more.</summary>
/// <param name="Id">The pull request's number.</param>
/// <param name="Title">In a few words.</param>
/// <param name="Text">What is new.</param>
/// <param name="HasNewChanges">Its code is another: the files show it.</param>
public sealed record StoppedWrite(int Id, string Title, string Text, bool HasNewChanges = false);
