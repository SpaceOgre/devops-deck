namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// The one icon of each kind, as a key in <c>Icons.axaml</c>, used wherever the kind shows: its rail page
/// (<c>PageDefinition.IconKey</c>), its rows, palette rows, side pane tabs, links to it and mention chips. A kind that has a
/// rail page uses that page's icon, so a redraw of the rail reaches every place the kind shows (a pipeline run had kept
/// an older drawing in its side pane tab and palette row after the rail's Pipelines icon changed).
/// <c>IconTests</c> checks the rail and the item kinds use these.
/// </summary>
public static class KindIcons
{
    /// <summary>My work's page.</summary>
    public const string Home = "Icon.Home";

    /// <summary>A pull request, and the Pull requests page.</summary>
    public const string PullRequest = "Icon.PullRequest";

    /// <summary>The Merge queue page (and a queue's header).</summary>
    public const string MergeQueue = "Icon.MergeQueue";

    /// <summary>The Sprints page.</summary>
    public const string Sprint = "Icon.Sprint";

    /// <summary>A version, and the Releases page.</summary>
    public const string Release = "Icon.Release";

    /// <summary>The Pipelines page, and a pipeline run: an arrow down into a machine.</summary>
    public const string Pipelines = "Icon.Pipelines";

    /// <summary>A pipeline run: the same drawing as the Pipelines page.</summary>
    public const string PipelineRun = Pipelines;

    /// <summary>The Deployments page and a deploy target.</summary>
    public const string Deployment = "Icon.Deployment";

    /// <summary>A deploy approval: a deployment's, so the Deployments page's drawing.</summary>
    public const string Approval = Deployment;

    /// <summary>A work item before its type is known (a type has its own icon, <c>WorkItemRules</c>).</summary>
    public const string WorkItem = "Icon.WorkItem";

    /// <summary>The Wiki page, and a page of a wiki: a book.</summary>
    public const string Wiki = "Icon.Wiki";

    /// <summary>The Settings page (and Connect, which is reached from it).</summary>
    public const string Settings = "Icon.Settings";

    /// <summary>A help topic.</summary>
    public const string Help = "Icon.Help";

    /// <summary>The icon of an item kind by its name (<see cref="ItemRef.Kind"/>); null for one not listed here.</summary>
    public static string? For(string kind) => kind switch
    {
        "pullrequest" => PullRequest,
        "workitem" => WorkItem,
        "pipelinerun" => PipelineRun,
        "approval" => Approval,
        WikiLink.ItemKind => Wiki,
        "help" => Help,
        _ => null,
    };
}
