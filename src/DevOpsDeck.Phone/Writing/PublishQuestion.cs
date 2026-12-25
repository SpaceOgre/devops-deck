using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>What is done to a draft. There is no way back to one on the phone.</summary>
public enum DraftChange
{
    Publish,
}

/// <summary>Publishing one draft, as the person is asked about it.</summary>
public sealed class PublishQuestion : PullRequestQuestion<DraftChange>
{
    internal PublishQuestion(PullRequestPage page, string commit, PullRequestSnapshot pr, Guid? me)
        : base(page, commit, pr, DraftChange.Publish) =>
        Merges = AutoCompleteBy(pr, me) is { } by
            ? new VoteNote("Auto-complete is on, so this can merge it", $"{by} set it. Once this is published, Azure DevOps can merge it, as soon as nothing holds it.") : null;

    /// <inheritdoc/>
    public override string Title => PublishRules.Question(PullRequest.Id);

    /// <summary>What it does, by the desktop's rules.</summary>
    public string Words => PublishRules.Effect(PullRequest);

    /// <summary>That it can merge the pull request; null when nothing merges it by itself.</summary>
    public VoteNote? Merges { get; }

    /// <inheritdoc/>
    public override string Confirm => "Publish";

    /// <summary>With auto-complete on it can merge.</summary>
    public override bool AsksWho => Merges is not null;

    /// <inheritdoc/>
    public override string PromptTitle => $"Publish !{PullRequest.Id}";
}
