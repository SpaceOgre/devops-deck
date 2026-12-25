using System.Text.Json;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Writing;

public enum AutoCompleteChange
{
    Set,
    Cancel,
}

/// <summary>One fact of what is asked: what it is about, and what is so, a line each.</summary>
public sealed record AutoCompleteFact(string Name, IReadOnlyList<string> Lines);

/// <summary>A way to merge that the target branch allows.</summary>
public sealed class AutoCompleteWay
{
    internal AutoCompleteWay(PullRequestMergeStrategy strategy, string targetBranch) =>
        (Strategy, Name, Meaning) = (strategy, MergeStrategyRules.Describe(strategy), MergeStrategyRules.Meaning(strategy, targetBranch));

    public string Name { get; }

    public string Meaning { get; }

    internal PullRequestMergeStrategy Strategy { get; }
}

/// <summary>Setting or cancelling auto-complete on one pull request, as the person is asked about it.</summary>
public sealed class AutoCompleteQuestion : PullRequestQuestion<AutoCompleteChange>
{
    private readonly MergeQueueSettings? _queue;

    private AutoCompleteQuestion(PullRequestPage page, string commit, PullRequestSnapshot pr, AutoCompleteChange change, ConnectionProfile? profile)
        : base(page, commit, pr, change) => _queue = profile?.MergeQueue;

    /// <summary>To set it, as it was just read.</summary>
    internal static AutoCompleteQuestion ToSet(PullRequestPage page, string commit, AutoCompleteRead read, ConnectionProfile? profile)
    {
        var pr = read.PullRequest;
        var profileDefault = profile?.PullRequests?.DefaultMergeStrategy;
        var decided = AutoCompleteRules.Strategy(pr, profileDefault);
        return new AutoCompleteQuestion(page, commit, pr, AutoCompleteChange.Set, profile)
        {
            Wait = read.Wait,
            Decided = decided,
            Ways = decided is not null ? []
                : [.. MergeStrategyRules.Allowed(pr.MergePolicy).Select(s => new AutoCompleteWay(s, pr.TargetBranch))],
            WhyAsked = decided is not null ? null
                : MergeStrategyRules.WhyAsked(MergeStrategyRules.Own(pr.Completion, pr.MergePolicy), pr.MergePolicy, profileDefault, pr.TargetBranch),
        };
    }

    /// <summary>To cancel it.</summary>
    internal static AutoCompleteQuestion ToCancel(PullRequestPage page, PullRequestSnapshot pr, ConnectionProfile? profile) => new(page, string.Empty, pr, AutoCompleteChange.Cancel, profile);

    /// <inheritdoc/>
    public override string Title => Change switch
    {
        AutoCompleteChange.Set => $"Set auto-complete on !{PullRequest.Id}?",
        AutoCompleteChange.Cancel => $"Cancel auto-complete on !{PullRequest.Id}?",
    };

    /// <summary>What it does.</summary>
    public string Words => Change switch
    {
        AutoCompleteChange.Set => "Azure DevOps merges it as you, once every check and review it waits for has passed.",
        AutoCompleteChange.Cancel => AutoCompleteRules.EffectOfCancel(PullRequest, _queue),
    };

    /// <inheritdoc/>
    public override string Confirm => Change switch
    {
        AutoCompleteChange.Set => "Set auto-complete",
        AutoCompleteChange.Cancel => "Cancel auto-complete",
    };

    /// <summary>It sets what merges the pull request. Cancelling merges nothing.</summary>
    public override bool AsksWho => Change == AutoCompleteChange.Set;

    /// <inheritdoc/>
    public override string PromptTitle => $"Set auto-complete on !{PullRequest.Id}";

    /// <summary>Whose it is first: a long title is cut there.</summary>
    public override string PromptText => OpenedBy is { } by ? $"{by}: {base.PromptText}" : base.PromptText;

    /// <summary>Whose pull request it is; null for my own.</summary>
    public string? OpenedBy => PullRequest.CreatedByMe ? null : $"Opened by {PullRequest.Author}";

    /// <inheritdoc/>
    public override bool IsReady => Change == AutoCompleteChange.Cancel || Strategy is not null;

    /// <summary>"Cancel" beside "Cancel auto-complete" would not say which is which.</summary>
    public override string Decline => Change switch
    {
        AutoCompleteChange.Set => base.Decline,
        AutoCompleteChange.Cancel => "Keep it",
    };

    /// <summary>Which of the <see cref="Ways"/> was chosen; null until one is.</summary>
    public AutoCompleteWay? Chosen { get; internal set; }

    /// <summary>How it is merged; null until it is chosen, where nothing decides it.</summary>
    internal PullRequestMergeStrategy? Strategy => Decided?.Strategy ?? Chosen?.Strategy;

    /// <summary>The ways to choose from; none when something decides it.</summary>
    public IReadOnlyList<AutoCompleteWay> Ways { get; private init; } = [];

    /// <summary>Why it is asked, or null.</summary>
    public string? WhyAsked { get; private init; }

    /// <summary>
    /// Whether the person says what becomes of the source branch: only where the pull request has no completion options. Options without a
    /// value for the branch do say: Azure DevOps leaves out what is false, so they keep it.
    /// </summary>
    public bool AsksBranch => Change == AutoCompleteChange.Set && PullRequest.Completion is null;

    /// <summary>Whether the source branch is deleted, where <see cref="AsksBranch"/>; at first the app's usual choice.</summary>
    public bool DeletesBranch { get; internal set; } = AutoCompleteDefaults.Default.DeleteSourceBranch;

    /// <summary>What the switch for it does, the same in both positions: nothing under it moves.</summary>
    public string BranchWords => $"On deletes {PullRequest.SourceBranch} after the merge, off keeps it";

    /// <summary>That it merges at once, or that this is not certain; null when something is open.</summary>
    public VoteNote? Merges => Wait switch
    {
        AutoCompleteWait.AtOnce => new("This merges it at once", $"Nothing that {PullRequest.TargetBranch} asks for is open, so Azure DevOps merges it right away."),
        AutoCompleteWait.NotKnown { Why: var why } => new("This can merge it", string.Join(" ", why.Select(WordsOf))),
        AutoCompleteWait.Open or null => null,
    };

    /// <summary>What else is so once it is set; none for cancelling.</summary>
    public IReadOnlyList<AutoCompleteFact> Facts
    {
        get
        {
            if (Change == AutoCompleteChange.Cancel)
            {
                return [];
            }

            var options = AutoCompleteRules.OptionsOf(PullRequest, Defaults);
            List<AutoCompleteFact> facts = [];
            if (Decided is { } decided)
            {
                facts.Add(new("Merge", [MergeStrategyRules.Describe(decided.Strategy), WordText.Capital(MergeStrategyRules.DescribeSource(decided.Source, PullRequest.TargetBranch))]));
            }

            facts.Add(new("Then",
            [
                // The switch says it where there is one.
                .. AsksBranch ? (IEnumerable<string>)[] : [AutoCompleteRules.BranchAfter(PullRequest, options)],
                WordText.Capital(AutoCompleteRules.WorkItemsAfter(options)),
                .. AsksBranch ? ["The pull request does not say, so this is the app's usual choice."] : AutoCompleteRules.Kept(options),
            ]));
            if (MergeQueueNote.OnSet(_queue, PullRequest).Trim() is { Length: > 0 } joins)
            {
                facts.Add(new("Merge queue", [joins]));
            }

            if (Wait is AutoCompleteWait.Open { What: var what })
            {
                facts.Add(new("Waits for", what));
            }
            else if (Wait is AutoCompleteWait.NotKnown { NotVoted: { Count: > 0 } names })
            {
                // Not "Waits for": that is what is not certain.
                facts.Add(new("Has not voted yet", names));
            }

            return facts;
        }
    }

    /// <summary>What it would wait for; null for cancelling.</summary>
    internal AutoCompleteWait? Wait { get; private init; }

    /// <summary>What is sent as the completion options. Only with a <see cref="Strategy"/>.</summary>
    internal GitPullRequestCompletionOptions Options =>
        AutoCompleteRules.Options(PullRequest, Strategy ?? throw new InvalidOperationException("No way to merge is chosen."), Defaults);

    // Only what the pull request does not say is taken from these.
    private AutoCompleteDefaults Defaults => AutoCompleteDefaults.Default with { DeleteSourceBranch = DeletesBranch };

    private MergeStrategyChoice? Decided { get; init; }

    private string WordsOf(AutoCompleteDoubt doubt) => doubt switch
    {
        AutoCompleteDoubt.Policy => $"It is not certain whether something that {PullRequest.TargetBranch} asks for is still open.",
        AutoCompleteDoubt.MergeStatus => "Azure DevOps does not say now whether it merges without conflicts.",
        AutoCompleteDoubt.VoteAgainst => "A reviewer rejected it or waits for the author, and it is not certain that this holds the merge.",
        AutoCompleteDoubt.Declined => "A required reviewer declined to review it, and it is not certain that this holds the merge.",
        AutoCompleteDoubt.NotVoted => "A required reviewer has not voted, and it is not certain that Azure DevOps waits for the vote.",
    };

    /// <summary>What is said when <see cref="HasOtherOptions"/>.</summary>
    internal const string OtherOptions = "How it is merged, or what happens after that, was changed meanwhile.";

    /// <summary>How it completes is not as it was shown. Also when it now says just what the app would have: the person may have chosen otherwise.</summary>
    internal static bool HasOtherOptions(PullRequestSnapshot shown, PullRequestSnapshot now) =>
        now.Completion is null != shown.Completion is null
        || TextOf(AutoCompleteRules.OptionsOf(now, AutoCompleteDefaults.Default)) != TextOf(AutoCompleteRules.OptionsOf(shown, AutoCompleteDefaults.Default));

    /// <summary>The options as they go over the wire: two that read the same are the same.</summary>
    internal static string TextOf(GitPullRequestCompletionOptions options) => JsonSerializer.Serialize(options, AdoJsonContext.Default.GitPullRequestCompletionOptions);
}
