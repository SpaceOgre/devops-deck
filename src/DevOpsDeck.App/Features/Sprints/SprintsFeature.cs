using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// Registers the "Sprints" page (third on the rail): the whole team's work in the relevant sprints. The slice's rules
/// (<see cref="SprintPhaseRules"/>, <see cref="LoadSprints"/>) are the Work items slice's too; the page composes that
/// slice's public contract (the team's list, rows, grouping, detail pane and keys). The selected work item's palette
/// commands come from the Work items slice (<c>IWorkItemPage</c>).
/// </summary>
public static class SprintsFeature
{
    /// <summary>The page's key: <c>--view sprints</c>.</summary>
    public const string PageKey = "sprints";

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            PageKey,
            "Sprints",
            KindIcons.Sprint,
            RailPlacement.Top,
            context => new SprintsViewModel(context.RequireConnection(), context.Services, context.Panes))
        {
            RequiresConnection = true,
            IsOfOneProject = true,
            ListsKinds = [WorkItems.WorkItemsFeature.ItemKind],
            Area = AccessArea.WorkItems,
        });
        shell.AddView<SprintsViewModel>(() => new SprintsView());
        shell.AddView<NewStoryForm>(() => new NewStoryFormView());
        shell.AddView<PlanReviewForm>(() => new PlanReviewView());
        shell.AddPageCommands(PageKey, Commands);
    }

    // The page's own commands, listed only while it is shown: its view, scope and filters.
    internal static IEnumerable<PaletteCommand> Commands(FeatureContext context)
    {
        if (context.Navigator.CurrentPage is not SprintsViewModel page)
        {
            yield break;
        }

        foreach (var option in page.ViewOptions.Where(o => o != page.SelectedView))
        {
            yield return new PaletteCommand(
                $"Sprints: show {option.Name.ToLowerInvariant()}",
                () => page.StartAction(SprintsViewModel.ViewAction + option.View.ToString().ToLowerInvariant()))
            {
                Detail = "view",
            };
        }

        yield return new PaletteCommand("Plan a sprint", () => page.StartAction(SprintsViewModel.ViewAction + "plan"))
        {
            Detail = "Sprints",
            Keywords = "planning backlog move stories next sprint",
            IconKey = "Icon.Story",
        };

        page.Levels.Update();
        foreach (var level in page.Levels.Options.Where(o => page.Levels.HasChoice && !(page.IsBacklogView && o == page.Levels.Selected)))
        {
            yield return new PaletteCommand($"Backlog: show {level.Name}", () => page.StartAction(SprintsViewModel.LevelAction + level.Name))
            {
                Detail = "level",
                IconKey = level.IconKey,
            };
        }

        foreach (var (scope, name) in new[] { (SprintsScope.Everyone, "everyone"), (SprintsScope.Mine, "mine") })
        {
            yield return new PaletteCommand($"Sprints: show {name}", () => page.StartAction(SprintsViewModel.ScopeActionPrefix + scope))
            {
                Detail = "scope",
            };
        }

        if (page.IsBacklogView)
        {
            yield return new PaletteCommand(
                $"Backlog: {page.Backlog.NewStoryText.ToLowerInvariant()}", () => page.StartAction(NewStory.ActionName))
            {
                Shortcut = "C",
                Detail = page.Backlog.StoryAvailability.Reason ?? "create",
                Keywords = "add story item create",
                IconKey = "Icon.Story",
            };
        }

        if (page.IsBacklogView && page.Backlog.FinishedText is { } finished)
        {
            yield return new PaletteCommand(
                $"Backlog: {(page.Backlog.ShowsFinished ? finished.Replace("Show ", "hide ", StringComparison.Ordinal) : finished.ToLowerInvariant())}",
                () => page.StartAction(SprintsViewModel.ShowFinishedAction))
            {
                Detail = "filter",
            };
        }

        if (page.IsBacklogView && page.Detail.Selected is { } selected)
        {
            var off = page.Backlog.ReorderOffReason(selected);
            foreach (var (words, keys, action) in new[]
            {
                ("up", "Alt+Up", ReorderBacklogStory.Up),
                ("down", "Alt+Down", ReorderBacklogStory.Down),
                ("to the top", "Alt+Home", ReorderBacklogStory.Top),
                ("to the bottom", "Alt+End", ReorderBacklogStory.Bottom),
            })
            {
                yield return new PaletteCommand($"Backlog: move {words}", () => page.StartAction(action))
                {
                    Shortcut = keys,
                    Detail = off ?? selected.Name,
                    Keywords = "reorder rearrange order rank priority",
                    IconKey = keys is "Alt+Up" or "Alt+Home" ? "Icon.ChevronUp" : "Icon.ChevronDown",
                };
            }
        }

        if (page.IsPlanView)
        {
            foreach (var command in PlanCommands(page))
            {
                yield return command;
            }

            yield break;
        }

        var list = page.IsBacklogView ? "Backlog" : "Sprints";
        if (page.IsBacklogView && !page.Levels.IsRequirement)
        {
            yield return new PaletteCommand("Sprints: filter by title or id", page.RequestFilterFocus) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
            yield break;
        }

        yield return new PaletteCommand($"{list}: expand all", () => page.StartAction(SprintsViewModel.ExpandAllAction))
        {
            Detail = "work item list",
            Keywords = "stories tasks bugs",
            IconKey = "Icon.ChevronDown",
        };
        yield return new PaletteCommand($"{list}: collapse all", () => page.StartAction(SprintsViewModel.CollapseAllAction))
        {
            Detail = "work item list",
            Keywords = "stories tasks bugs",
            IconKey = "Icon.ChevronUp",
        };

        yield return new PaletteCommand("Sprints: filter by title or id", page.RequestFilterFocus) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
        if (page.IsSprintsView && page.Board.IsFiltered)
        {
            yield return new PaletteCommand("Sprints: clear filters", () => page.StartAction(SprintsViewModel.ClearFiltersAction)) { Detail = "filter", IconKey = "Icon.Close" };
        }
    }

    // The Plan view's own commands.
    private static IEnumerable<PaletteCommand> PlanCommands(SprintsViewModel page)
    {
        var plan = page.Plan;
        yield return new PaletteCommand("Plan: review and send", () => _ = plan.ReviewAsync())
        {
            Shortcut = "Ctrl+Enter",
            Detail = plan.Draft.IsEmpty ? "nothing planned" : PlanStore.BarText(plan.Draft.Count),
        };
        yield return new PaletteCommand("Plan: discard", () => _ = plan.DiscardAsync()) { Detail = plan.Draft.IsEmpty ? "nothing planned" : "drops the plan" };
        yield return new PaletteCommand("Plan: move to the other side", plan.MoveAcross) { Shortcut = "S", Detail = plan.Selected?.Item.Name ?? "nothing selected" };
        if (plan.Selected is { } row)
        {
            foreach (var action in new[] { WorkItems.WorkItemActions.Open, WorkItems.WorkItemActions.CopyId, WorkItems.WorkItemActions.CopyLink })
            {
                yield return new PaletteCommand(action.Title, () => page.StartAction(action.Name)) { Detail = row.Item.Name, Shortcut = action.Shortcut };
            }
        }

        yield return new PaletteCommand("Plan: tick or untick", () => plan.Tick(plan.Selected)) { Shortcut = "Space", Detail = plan.Selected?.Item.Name ?? "nothing selected" };
        yield return new PaletteCommand("Plan: take back from the plan", () => plan.RemoveSelected()) { Shortcut = "Delete", Detail = plan.Selected?.Item.Name ?? "nothing selected" };
        foreach (var side in new[] { plan.Left, plan.Right })
        {
            foreach (var choice in side.Choices.Where(c => c.IsEnabled && !c.IsChosen))
            {
                var where = side.IsLeft ? "left" : "right";
                yield return new PaletteCommand($"Plan: show {choice.Name} on the {where}", choice.Choose) { Detail = choice.Detail };
            }
        }

        yield return new PaletteCommand("Sprints: filter by title or id", page.RequestFilterFocus) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
    }
}
