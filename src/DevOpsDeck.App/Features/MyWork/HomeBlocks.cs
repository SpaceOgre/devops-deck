using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>A block of home the user can order and turn off (Settings › Pages).</summary>
/// <param name="Key">The key saved in <c>settings.json</c>.</param>
/// <param name="Title">The block's name.</param>
/// <param name="IconKey">Its kind's icon.</param>
public sealed record HomeBlock(string Key, string Title, string IconKey);

/// <summary>Home's blocks, in the app's order, and the ones the settings show: the slice's contract with Settings.</summary>
public static class HomeBlocks
{
    public const string Approvals = "approvals";
    public const string PullRequests = "pullrequests";
    public const string Runs = "runs";
    public const string WorkItems = "workitems";

    /// <summary>Every block, in the order home shows them until the user changes it.</summary>
    public static IReadOnlyList<HomeBlock> All { get; } =
    [
        new(Approvals, "Deploy approvals", KindIcons.Approval),
        new(PullRequests, "My pull requests", KindIcons.PullRequest),
        new(Runs, "My pipeline runs", KindIcons.PipelineRun),
        new(WorkItems, "My work items", KindIcons.WorkItem),
    ];

    /// <summary>Every block's key in the user's order, on or off.</summary>
    public static IReadOnlyList<string> Ordered(PageLayoutSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return PageLayoutSettings.Arrange([.. All.Select(b => b.Key)], settings.Blocks);
    }

    /// <summary>The keys of the blocks home shows, in order.</summary>
    public static IReadOnlyList<string> Shown(PageLayoutSettings settings) =>
        [.. Ordered(settings).Where(k => !settings.IsBlockOff(k))];
}
