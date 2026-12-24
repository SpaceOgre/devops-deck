using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Search;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Features.WorkItems;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// Every feature slice, one line each. Adding a slice is its folder under <c>Features/</c> and one line here;
/// the order of the lines is the order of the rail.
/// </summary>
internal static class Features
{
    public static void RegisterAll(ShellBuilder shell)
    {
        MyWorkFeature.Register(shell);
        PullRequestsFeature.Register(shell);
        MergeQueueFeature.Register(shell);
        SprintsFeature.Register(shell);
        ReleasesFeature.Register(shell);
        WorkItemsFeature.Register(shell);
        PipelinesFeature.Register(shell);
        DeploymentsFeature.Register(shell);
        GitTagsFeature.Register(shell);
        WikiFeature.Register(shell);
        ConnectFeature.Register(shell);
        SettingsFeature.Register(shell);
        HelpFeature.Register(shell);
        SearchFeature.Register(shell);
    }
}
