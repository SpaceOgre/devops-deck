using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>A block of home the user can order and turn off (Settings › Pages).</summary>
/// <param name="Key">The key saved in <c>settings.json</c>.</param>
/// <param name="Title">The block's name.</param>
/// <param name="IconKey">Its kind's icon.</param>
/// <param name="Area">The part of Azure DevOps it shows: while that is refused the block is left out.</param>
public sealed record HomeBlock(string Key, string Title, string IconKey, AccessArea Area);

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
        new(Approvals, "Deploy approvals", KindIcons.Approval, AccessArea.Approvals),
        new(PullRequests, "My pull requests", KindIcons.PullRequest, AccessArea.PullRequests),
        new(Runs, "My pipeline runs", KindIcons.PipelineRun, AccessArea.Runs),
        new(WorkItems, "My work items", KindIcons.WorkItem, AccessArea.WorkItems),
    ];

    /// <summary>Every block's key in the user's order, on or off.</summary>
    public static IReadOnlyList<string> Ordered(PageLayoutSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return PageLayoutSettings.Arrange([.. All.Select(b => b.Key)], settings.Blocks);
    }

    /// <summary>The blocks the user has on that are left out, because Azure DevOps refused what they show.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="project">The project; the first when left out.</param>
    public static IEnumerable<HomeBlock> LeftOut(AppSettings settings, ProjectKey? project = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var access = project is null ? AccessSettings.Of(settings) : AccessSettings.Of(settings, project);
        return All.Where(b => !settings.PageOptions.IsBlockOff(b.Key) && access.LeavesOut(AccessSettings.BlockKey(b.Key), b.Area));
    }

    /// <summary>The keys of the blocks home shows, in order: on, and not left out.</summary>
    public static IReadOnlyList<string> Shown(AppSettings settings)
    {
        var leftOut = LeftOut(settings).Select(b => b.Key).ToHashSet();
        return [.. SwitchedOn(settings.PageOptions).Where(k => !leftOut.Contains(k))];
    }

    /// <summary>
    /// <see cref="Shown(AppSettings)"/> for one of the projects: without what Azure DevOps refuses there, and for a project
    /// that shows what needs me (<see cref="ProjectFollow.WhatNeedsMe"/>) without its work items.
    /// </summary>
    public static IReadOnlyList<string> Shown(AppSettings settings, ActiveConnection project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var leftOut = LeftOut(settings, project.Key).Select(b => b.Key).ToHashSet();
        return [.. SwitchedOn(settings.PageOptions).Where(k => !leftOut.Contains(k) && (k != WorkItems || project.IsFirst || project.Follow == ProjectFollow.Everything))];
    }

    /// <summary>The keys of the blocks the user has on, in order.</summary>
    public static IReadOnlyList<string> SwitchedOn(PageLayoutSettings settings) =>
        [.. Ordered(settings).Where(k => !settings.IsBlockOff(k))];
}
