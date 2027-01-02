using System.Globalization;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A page that shows pipeline runs with a selection (home, the Pipelines page). The palette reads the selection's detail
/// pane through <see cref="Shared.Panes.IPanePage.SubjectContent"/>.
/// </summary>
public interface IPipelineRunPage
{
    /// <summary>The page's runs (home's: mine); null without a connection, or on a page that shows other runs.</summary>
    PipelineRunPanel? PipelineRuns { get; }
}

/// <summary>A page that shows the deploy approvals waiting for me (home).</summary>
public interface IApprovalPage
{
    /// <summary>The page's approvals; null without a connection.</summary>
    ApprovalPanel? Approvals { get; }
}

/// <summary>
/// Registers the "Pipelines" page (the project's recent runs) and the palette commands for the selected pipeline run and
/// the selected deploy approval. The home page composes the slice's public contract for my runs and approvals
/// (<see cref="PipelineRunPanel"/>, <see cref="PipelineRunSections"/>, <see cref="PipelineRunDetailView"/>,
/// <see cref="PipelineKeyboard"/>, and their approval counterparts).
/// </summary>
public static class PipelinesFeature
{
    /// <summary>The page's key: <c>--view pipelines</c>.</summary>
    public const string PageKey = "pipelines";

    /// <summary>The kind of item a pipeline run is beside the selection (<see cref="Shared.Items.ItemRef"/>): id the build id.</summary>
    public const string RunItemKind = "pipelinerun";

    /// <summary>The kind of item a deploy approval is beside the selection: id the approval's GUID.</summary>
    public const string ApprovalItemKind = "approval";

    /// <summary>
    /// Whether the deploy approvals of <paramref name="project"/> are left out, because Azure DevOps refused them and the user does not show home's block
    /// of them anyway: no page then reads them.
    /// </summary>
    public static bool AreApprovalsLeftOut(AppSettings settings, ProjectKey project) =>
        AccessSettings.Of(settings, project).LeavesOut(AccessSettings.BlockKey(HomeBlocks.Approvals), AccessArea.Approvals);

    /// <summary>Whether the page is left out for <paramref name="project"/>, because Azure DevOps refused the runs there.</summary>
    public static bool IsLeftOut(AppSettings settings, ProjectKey project) => AccessSettings.Of(settings, project).LeavesOut(AccessSettings.PageKey(PageKey), AccessArea.Runs);

    /// <summary>Whether the Library of <paramref name="project"/> is left out, because Azure DevOps refused the variable groups or the token has no scope for them.</summary>
    public static bool IsLibraryLeftOut(AppSettings settings, ProjectKey project) => AccessSettings.Of(settings, project).IsRefused(AccessArea.Library);

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            PageKey,
            "Pipelines",
            KindIcons.Pipelines,
            RailPlacement.Top,
            context => new PipelinesViewModel(context.RequireConnection(), context.Services, context.Panes))
        {
            RequiresConnection = true,
            IsOfOneProject = true,
            ListsKinds = [RunItemKind],
            Area = AccessArea.Runs,
            CreateForAll = context => PipelinesViewModel.OfAll(context.Services, context.Panes),
        });
        shell.AddView<PipelinesViewModel>(() => new PipelinesView());
        shell.AddPageCommands(PageKey, Commands);
        shell.AddSubjectCommands(SubjectCommands);
        shell.AddItemKind(new ItemKindDefinition(RunItemKind, "pipeline run", OpenRun)
        {
            Keys = PipelineKeyboard.Kind,
            Area = AccessArea.Runs,
            WebAddress = (connection, id) => ItemAddresses.IdOf(id) is { } run ? PipelineRunAddress.Url(connection, run) : null,
            Address = Shared.Items.ItemAddressKind.PipelineRun,
            Peek = PipelineRunPeek.ReadAsync,
        });
        shell.AddItemKind(new ItemKindDefinition(ApprovalItemKind, "deploy approval", OpenApproval) { Area = AccessArea.Approvals, Keys = ApprovalKeyboard.Kind });
        foreach (var feed in PipelineNotifications.Feeds())
        {
            shell.AddNotificationKind(feed);
        }

        // The detail panes a tab beside the selection shows (an item tab's Content).
        shell.AddView<PipelineRunDetailViewModel>(() => new PipelineRunDetailView());
        shell.AddView<PipelineDetailViewModel>(() => new PipelineDetailView());
        shell.AddView<LibraryDetailViewModel>(() => new LibraryDetailView());
        shell.AddView<EditGroupForm>(() => new EditGroupFormView());
        shell.AddView<ApprovalDetailViewModel>(() => new ApprovalDetailView());

        // Run new's dialog choices (inside the confirm dialog).
        shell.AddView<RunPipelineForm>(() => new RunPipelineFormView());
    }

    // The build id ("9117"), while connected.
    private static PipelineRunItemTab? OpenRun(FeatureContext context, string id) =>
        int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            && context.Connection is { } connection
            ? new PipelineRunItemTab(number, connection, context.Services, context.Navigator, context.Panes)
            : null;

    // The approval's GUID, while connected.
    private static ApprovalItemTab? OpenApproval(FeatureContext context, string id) =>
        Guid.TryParse(id, CultureInfo.InvariantCulture, out var approval) && approval != Guid.Empty
            && context.Connection is { } connection
            ? new ApprovalItemTab(approval, connection, context.Services, context.Navigator)
            : null;

    private static IEnumerable<PaletteCommand> Commands(FeatureContext context)
    {
        if (context.Navigator.CurrentPage is PipelinesViewModel shown)
        {
            // The views not shown.
            if (!shown.IsRunsView)
            {
                yield return new PaletteCommand("Pipelines: show the runs", () => shown.StartAction(PipelinesViewModel.ViewAction + "runs")) { Shortcut = "Ctrl+1", Detail = "view: the project's recent runs" };
            }

            if (!shown.IsPipelinesView)
            {
                yield return new PaletteCommand("Pipelines: show the pipelines", () => shown.StartAction(PipelinesViewModel.ViewAction + "pipelines"))
                {
                    Shortcut = "Ctrl+2",
                    Detail = "view: one row per pipeline, by folder",
                    Keywords = "pipelines view definitions folders latest run",
                };
            }

            if (!shown.IsLibraryView && shown.ViewOptions.Any(o => o.View == PipelinesPageView.Library))
            {
                yield return new PaletteCommand("Pipelines: show the library", () => shown.StartAction(PipelinesViewModel.ViewAction + "library"))
                {
                    Shortcut = "Ctrl+3",
                    Detail = "view: the project's variable groups",
                    Keywords = "library view variable groups variables secrets",
                };
            }
        }

        if (context.Navigator.CurrentPage is PipelinesViewModel { IsLibraryView: true } library)
        {
            yield return new PaletteCommand("Library: filter by group, variable or value", () => library.RequestFilterFocus()) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
            if (library.VariableGroups.Filter.Length > 0)
            {
                yield return new PaletteCommand("Library: clear the filter", () => library.StartAction(PipelinesViewModel.ClearFiltersAction)) { Detail = "filter", IconKey = "Icon.Close" };
            }

            // The groups by name; never a variable.
            foreach (var panel in library.VariableGroups.Panels.All)
            {
                foreach (var group in panel.Groups)
                {
                    yield return new PaletteCommand($"Variable group: {group.Name}", () => panel.StartAction(LibraryPanel.SelectAction + group.Id.ToString(CultureInfo.InvariantCulture)))
                    {
                        Detail = library.IsOfAll ? $"{panel.Connection.Project} · select it in the library" : "select it in the library",
                        Keywords = "library variable group",
                    };
                }
            }
        }

        if (context.Navigator.CurrentPage is PipelinesViewModel { IsPipelinesView: true } pipelines)
        {
            yield return new PaletteCommand("Pipelines: filter by name", () => pipelines.RequestFilterFocus()) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
            if (pipelines.Catalog.Filter.Length > 0)
            {
                yield return new PaletteCommand("Pipelines: clear the filter", () => pipelines.StartAction(PipelinesViewModel.ClearFiltersAction)) { Detail = "filter", IconKey = "Icon.Close" };
            }

            foreach (var panel in pipelines.Catalog.Panels.All)
            {
                foreach (var pipeline in panel.RunnableRows())
                {
                    yield return RunNew(pipelines, panel.Connection, pipeline.Name, () => panel.StartAction(ProjectPipelineRunPanel.RunPipelineAction + pipeline.IdText));
                }
            }
        }

        if (context.Navigator.CurrentPage is PipelinesViewModel { IsRunsView: true } page)
        {
            // The scope not shown.
            yield return page.Runs.Scope == PipelineRunScope.Everyone
                ? new PaletteCommand("Pipelines: show my runs", () => page.StartAction(ProjectPipelineRunPanel.ScopeAction + "mine")) { Detail = "scope" }
                : new PaletteCommand("Pipelines: show everyone's runs", () => page.StartAction(ProjectPipelineRunPanel.ScopeAction + "everyone")) { Detail = "scope" };
            yield return new PaletteCommand("Pipelines: filter by pipeline, run or id", () => page.RequestFilterFocus()) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
            if (page.Runs.IsFiltered)
            {
                yield return new PaletteCommand("Pipelines: clear filters", () => page.StartAction(PipelinesViewModel.ClearFiltersAction)) { Detail = "filter", IconKey = "Icon.Close" };
            }

            // Which pipelines are read: hide the selected run's, show them all again, or choose in the picker.
            if (page.Panel.Detail.Selected?.Snapshot is { } run)
            {
                yield return new PaletteCommand($"Pipelines: hide {run.Pipeline}", () => page.StartAction(ProjectPipelineRunPanel.HideSelectedPipelineAction))
                {
                    Detail = "the selected run's pipeline",
                    Keywords = "hide pipeline noisy",
                };
            }

            if (page.Runs.HasHidden)
            {
                yield return new PaletteCommand("Pipelines: show all pipelines", () => page.StartAction(ProjectPipelineRunPanel.ShowAllPipelinesAction)) { Detail = page.Runs.HiddenText };
            }

            // Run new: one command per pipeline the page knows (the palette's text finds the one), none for a deploy pipeline.
            foreach (var panel in page.Panels)
            {
                foreach (var pipeline in panel.RunnablePipelines())
                {
                    yield return RunNew(page, panel.Connection, pipeline.Name, () => panel.StartAction(ProjectPipelineRunPanel.RunPipelineAction + pipeline.Id.ToString(CultureInfo.InvariantCulture)));
                }
            }

            yield return new PaletteCommand("Pipelines: choose which pipelines show", () => page.StartAction(ProjectPipelineRunPanel.PickPipelinesAction)) { Detail = "hide pipelines" };

            // The windows not shown.
            foreach (var days in PipelineRunSettings.Windows.Where(d => d != page.Runs.WindowDays))
            {
                yield return new PaletteCommand($"Pipelines: show the {ProjectPipelineRunRules.WindowName(days).ToLowerInvariant()}", () => page.StartAction(ProjectPipelineRunPanel.WindowAction + days.ToString(CultureInfo.InvariantCulture)))
                {
                    Detail = "window",
                };
            }
        }

        // Of all projects it says which one it runs in: two may have a pipeline of the same name.
        static PaletteCommand RunNew(PipelinesViewModel page, ActiveConnection project, string pipeline, Action start) =>
            new(page.IsOfAll ? $"Run pipeline in {project.Project}: {pipeline}…" : $"Run pipeline: {pipeline}…", start)
            {
                Detail = "run new, at its default branch",
                Keywords = "run new queue build pipeline",
                IconKey = PipelineActions.RunNew.Icon,
            };
    }

    /// <summary>
    /// The commands on one deploy approval's or pipeline run's detail pane (the page's selection, or a side pane tab's
    /// content): its actions, the job log's, and the items its links open beside. Each acts on that pane only.
    /// </summary>
    internal static IEnumerable<PaletteCommand> SubjectCommands(FeatureContext context, object content)
    {
        if (content is ApprovalDetailViewModel { Selected: { } approval } approvalDetail)
        {
            foreach (var action in ApprovalActions.All)
            {
                yield return new PaletteCommand(action.Title, () => approvalDetail.StartAction(action.Name)) { Detail = approval.Name, Shortcut = action.Shortcut }
                    .For(action, approvalDetail.CanStart(action.Name));
            }

            if (approvalDetail.Top.HasTargets && approvalDetail.News is { IsOpen: false } news && news.Blocks.Any(b => b.HasItems))
            {
                yield return new PaletteCommand("Deploy approval: show the work items that are new", () => approvalDetail.StartAction(ApprovalDetailViewModel.ShowNewAction))
                { Detail = approval.Name, IconKey = KindIcons.WorkItem };
            }

            // Its run, the newer run and the new work items while they are listed (its links).
            foreach (var link in approvalDetail.Links.Items.Select(i => i.Value).OfType<Shared.Items.ItemLink>())
            {
                var item = link.Ref;
                yield return new PaletteCommand($"Deploy approval: open {link.Label} beside", () => context.Navigator.OpenBeside(item)) { Detail = link.Title, IconKey = KindIcons.For(item.Kind) };
            }

            yield break;
        }

        if (content is PipelineDetailViewModel { Selected: { } pipeline } pipelineDetail)
        {
            foreach (var action in PipelineListActions.All)
            {
                yield return new PaletteCommand(action.Title, () => pipelineDetail.StartAction(action.Name)) { Detail = pipeline.SubjectName, Shortcut = action.Shortcut }.For(action, pipelineDetail.CanStart(action.Name));
            }

            // Its recent runs, beside.
            foreach (var run in pipelineDetail.RecentRuns)
            {
                var item = ((IPaneSubject)run).Ref;
                yield return new PaletteCommand($"Pipeline: open run {run.RunName} beside", () => context.Navigator.OpenBeside(item)) { Detail = $"{pipeline.SubjectName} · {run.StateText}", IconKey = KindIcons.PipelineRun };
            }

            yield break;
        }

        if (content is LibraryDetailViewModel { Selected: { } variables } library)
        {
            foreach (var action in LibraryActions.All)
            {
                yield return new PaletteCommand(action.Title, () => library.StartAction(action.Name)) { Detail = variables.SubjectName, Shortcut = action.Shortcut }.For(action, library.CanStart(action.Name));
            }

            yield break;
        }

        if (content is not PipelineRunDetailViewModel { Selected: { } row } detail)
        {
            yield break;
        }

        foreach (var listed in PipelineActions.All)
        {
            // R's wording follows the run (rerun failed jobs, retry the stopped stage, or its jobs on a run without stages).
            var action = listed.Name == PipelineActions.RerunFailedJobs.Name ? detail.RerunAction : listed;
            yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Detail = row.Name, Shortcut = action.Shortcut }.For(action, detail.CanStart(action.Name));
        }

        // The chosen stage's Rerun menu.
        foreach (var entry in detail.IsLogOpen ? [] : detail.Reruns.ForChosen())
        {
            yield return new PaletteCommand(entry.Title, entry.Start) { Detail = $"{row.Name} · {entry.Detail}", Keywords = "rerun retry stage again" }.For(entry.Action, canRun: true);
        }

        if (detail.CanSendToClaude)
        {
            yield return new PaletteCommand("Pipeline run: send the failed job to Claude", () => detail.StartAction(PipelineRunDetailViewModel.SendToClaudeAction))
            {
                Detail = row.Name,
                IconKey = "Icon.Code",
                Keywords = "claude ai prompt ask help",
            };
        }

        // My work's runs can be hidden from it (not a run beside, nor the Pipelines page).
        if (context.Navigator.CurrentPage is IPipelineRunPage { PipelineRuns: { } runs } && ReferenceEquals(runs.Detail, detail)
            && row.Snapshot is { IsActive: false })
        {
            yield return row.IsHidden
                ? new PaletteCommand("Pipeline run: bring back to My work", () => runs.StartAction(PipelineRunPanel.BringBackAction)) { Detail = row.Name, IconKey = "Icon.Undo" }
                : new PaletteCommand("Pipeline run: hide from My work", () => runs.StartAction(PipelineRunPanel.HideAction)) { Detail = row.Name, Shortcut = "Del", IconKey = "Icon.Close", Keywords = "hide failed run dismiss" };
        }

        // The job log: open the job to look at first (a failed one), or, while a log is shown, act on it.
        if (detail.IsLogOpen)
        {
            yield return new PaletteCommand(row.ShowsJobsOnly ? "Pipeline run: back to the jobs" : "Pipeline run: back to the stages", () => detail.StartAction(PipelineRunDetailViewModel.CloseLogAction)) { Detail = row.Name, Shortcut = "Esc", IconKey = "Icon.Back" };
            yield return new PaletteCommand("Pipeline run: refresh the job", () => detail.StartAction(PipelineRunDetailViewModel.RefreshLogAction)) { Detail = row.Name, Shortcut = "F5", Keywords = "refresh the log", IconKey = "Icon.Refresh" };
            yield return new PaletteCommand("Pipeline run: find in the log", () => detail.StartAction(PipelineRunDetailViewModel.FindAction)) { Detail = row.Name, Shortcut = "Ctrl+F", IconKey = "Icon.Search" };
            yield return new PaletteCommand("Pipeline run: move the keys between the steps and the log", () => detail.StartAction(PipelineRunDetailViewModel.FocusLogStepsAction)) { Detail = row.Name, Shortcut = "F" };
        }
        else if (PipelineRunRules.FirstJobToOpen(row.Snapshot?.Stages) is not null)
        {
            yield return new PaletteCommand("Pipeline run: open the job log", () => detail.StartAction(PipelineRunDetailViewModel.OpenJobAction)) { Detail = row.Name };
        }

        if (!detail.IsLogOpen && detail.IsStagesTab && detail.HasFoldableJobs)
        {
            yield return new PaletteCommand("Stages: expand all jobs", detail.ExpandAllJobs) { Detail = row.Name, IconKey = "Icon.ChevronDown" };
            yield return new PaletteCommand("Stages: collapse all jobs", detail.CollapseAllJobs) { Detail = row.Name, IconKey = "Icon.ChevronUp" };
        }

        if (!detail.IsLogOpen && detail.IsCoverageTab && detail.Tests.CoverageTree.HasFolders)
        {
            var tree = detail.Tests.CoverageTree;
            yield return new PaletteCommand("Coverage: expand all folders", tree.ExpandAll) { Detail = row.Name, IconKey = "Icon.ChevronDown" };
            yield return new PaletteCommand("Coverage: collapse all folders", tree.CollapseAll) { Detail = row.Name, IconKey = "Icon.ChevronUp" };
        }

        // The pane's tabs (keys 1–3).
        foreach (var tab in RunPaneTabs.All)
        {
            yield return new PaletteCommand($"Pipeline run: show {RunPaneTabs.Name(tab)}", () => detail.StartAction(RunPaneTabs.ActionName(tab)))
            {
                Detail = row.Name,
                Shortcut = RunPaneTabs.Shortcut(tab),
            };
        }

        // The pull request it validates and the approvals its stages wait for (its links), whichever tab is shown.
        foreach (var link in new ICursorRow?[] { row.PullRequestLink }.Concat(row.Stages.Select(s => s.Approval)).OfType<ItemLinkRow>())
        {
            var item = link.Ref;
            yield return new PaletteCommand($"Pipeline run: open {link.Label} beside", () => context.Navigator.OpenBeside(item)) { Detail = link.Note, IconKey = KindIcons.For(item.Kind) };
        }
    }
}
