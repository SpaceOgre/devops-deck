using System.Globalization;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// A page that shows work items with a selection (home, the Sprints page). The palette reads the selection's detail pane
/// through <see cref="Shared.Panes.IPanePage.SubjectContent"/> and lists <see cref="WorkItemsFeature.SubjectCommands"/> for it.
/// </summary>
public interface IWorkItemPage
{
    /// <summary>The page's work item detail pane (its selection and actions); null without a connection.</summary>
    WorkItemDetailViewModel? WorkItemDetail { get; }
}

/// <summary>
/// Registers the palette commands for the selected work item. The slice has no page of its own: the home page
/// composes its public contract (<see cref="WorkItemPanel"/>, <see cref="WorkItemSections"/>,
/// <see cref="WorkItemDetailView"/>, <see cref="WorkItemKeyboard"/>), and the Sprints page the team's
/// (<see cref="TeamWorkItemLists"/>, <see cref="WorkItemRowViewModel"/> with <see cref="WorkItemRowStyle.Team"/>,
/// <see cref="WorkItemRules"/>' grouping and progress, the same detail pane and keys).
/// </summary>
public static class WorkItemsFeature
{
    /// <summary>The kind of item a work item is beside the selection (<see cref="Shared.Items.ItemRef"/>): id the work item id.</summary>
    public const string ItemKind = Shared.Items.ItemKinds.WorkItem;

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddSubjectCommands(SubjectCommands);
        shell.AddItemKind(new ItemKindDefinition(ItemKind, "work item", OpenItem)
        {
            Keys = WorkItemKeyboard.Kind,
            Area = AccessArea.WorkItems,
            WebAddress = (connection, id) => ItemAddresses.IdOf(id) is { } item ? OpenWorkItemInBrowser.Url(connection, item) : null,
            Address = Shared.Items.ItemAddressKind.WorkItem,
            Peek = WorkItemPeek.ReadAsync,
        });
        shell.AddSearchSource(WorkItemSearch.Source);
        shell.AddNotificationKind(WorkItemNotifications.Feed());

        // The detail pane a work item tab beside the selection shows (its Content).
        shell.AddView<WorkItemDetailViewModel>(() => new WorkItemDetailView());

        // The Edit dialog's content.
        shell.AddView<EditWorkItemForm>(() => new EditWorkItemFormView());
    }

    // "4102" or "#4102", while connected.
    private static WorkItemItemTab? OpenItem(FeatureContext context, string id) =>
        int.TryParse(id.TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            && context.Connection is { } connection
            ? new WorkItemItemTab(number, connection, context.Services, context.Navigator)
            : null;

    /// <summary>
    /// The commands on one work item's detail pane (the page's selection, or a side pane tab's content): move to each
    /// allowed state, assign to me, open, copy, and its parent, children and pull requests to open beside. Each acts on that pane only.
    /// </summary>
    internal static IEnumerable<PaletteCommand> SubjectCommands(FeatureContext context, object content)
    {
        if (content is not WorkItemDetailViewModel { Selected: { Snapshot: { } item } } detail)
        {
            yield break;
        }

        var name = item.Name;
        foreach (var option in detail.StateOptions)
        {
            yield return new PaletteCommand(WorkItemActions.MoveToTitle(option.Name), () => detail.StartAction(WorkItemActions.StatePrefix + option.Name))
            {
                Detail = name,
                Shortcut = option.Shortcut,
                IconKey = WorkItemActions.NextState.Icon,
                QuickRank = option.IsNext ? WorkItemActions.NextState.Main : null,
            };
        }

        if (detail.HasClaude)
        {
            yield return new PaletteCommand("Work item: send to Claude", () => detail.StartAction(WorkItemDetailViewModel.SendToClaudeAction))
            {
                Detail = name,
                IconKey = "Icon.Code",
                Keywords = "claude ai prompt ask help",
            };
        }

        if (detail.EditAction.CanRun)
        {
            yield return new PaletteCommand(WorkItemActions.Edit.Title, () => detail.StartAction(WorkItemActions.Edit.Name))
            {
                Detail = name,
                Shortcut = WorkItemActions.Edit.Shortcut,
                IconKey = WorkItemActions.Edit.Icon,
                Keywords = "change title description acceptance criteria parent assignee",
            };
        }

        // Move to sprint: the picker, and the two moves people make most without it.
        yield return new PaletteCommand(WorkItemActions.Tags.Title, () => detail.StartAction(WorkItemActions.Tags.Name))
        {
            Shortcut = WorkItemActions.Tags.Shortcut,
            Detail = name,
        };
        foreach (var chip in detail.TagEditing.Chips.Where(c => c.CanRemove))
        {
            var tag = chip.Name;
            yield return new PaletteCommand($"Work item: remove tag {tag}", () => detail.StartAction($"{TagNames.RemoveAction}:{tag}")) { Detail = name };
        }

        if (detail.MoveToSprintAction.CanRun)
        {
            yield return new PaletteCommand(WorkItemActions.MoveToSprint.Title, () => detail.StartAction(WorkItemActions.MoveToSprint.Name))
            {
                Detail = name,
                Shortcut = WorkItemActions.MoveToSprint.Shortcut,
                IconKey = WorkItemActions.MoveToSprint.Icon,
            };
            foreach (var target in new[] { detail.NextSprintTarget, detail.BacklogTarget }.OfType<MoveTarget>())
            {
                yield return new PaletteCommand(WorkItemActions.MoveToTargetTitle(target), () => detail.StartMove(target)) { Detail = name, IconKey = WorkItemActions.MoveToSprint.Icon };
            }
        }

        foreach (var action in new[] { WorkItemActions.AssignToMe, WorkItemActions.NewComment, WorkItemActions.Open, WorkItemActions.CopyId, WorkItemActions.CopyLink })
        {
            yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Detail = name, Shortcut = action.Shortcut }.For(action, detail.CanStart(action.Name));
        }

        foreach (var comment in detail.Comments.Where(c => c.Edit?.CanExecute(c) == true))
        {
            var action = WorkItemCommentEditing.ActionPrefix + comment.Id.ToString(CultureInfo.InvariantCulture);
            yield return new PaletteCommand($"Work item: edit your comment from {comment.AgeToolTip}…", () => detail.StartAction(action))
            {
                Detail = name,
                IconKey = WorkItemActions.Edit.Icon,
                Keywords = "change text",
            };
        }

        // Its sections, as keys 1 and 2 show them.
        foreach (var tab in WorkItemTabs.All)
        {
            if (tab != detail.SelectedTab)
            {
                yield return new PaletteCommand($"Work item: show {WorkItemTabs.Name(tab)}", () => detail.StartAction(WorkItemTabs.ActionName(tab)))
                {
                    Detail = name,
                    Shortcut = WorkItemTabs.Shortcut(tab),
                };
            }
        }

        // Its parent and its children (the pane's links), opened beside as a click on one would.
        foreach (var link in detail.Links.Items.Select(i => i.Value).OfType<Shared.Items.ItemLink>())
        {
            var parent = link.Ref;
            yield return new PaletteCommand($"Work item: open {link.Label} beside", () => context.Navigator.OpenBeside(parent)) { Detail = link.Title, IconKey = Shared.Items.KindIcons.For(parent.Kind) };
        }

        foreach (var child in detail.Links.Items.Select(i => i.Value).OfType<WorkItemChild>())
        {
            var childRef = child.RefIn(detail.Top.Connection);
            yield return new PaletteCommand($"Work item: open {child.Item.Snapshot.Name} beside", () => context.Navigator.OpenBeside(childRef)) { Detail = child.Item.Title, IconKey = Shared.Items.KindIcons.WorkItem };
        }

        // Its pull requests (the Pull requests section), as a click on one would open them.
        foreach (var row in detail.Links.Items.Select(i => i.Value).OfType<WorkItemPullRequestRow>())
        {
            if (row.Ref is { } pullRequest)
            {
                yield return new PaletteCommand($"Work item: open {row.Label} beside", () => context.Navigator.OpenBeside(pullRequest)) { Detail = row.Title, IconKey = Shared.Items.KindIcons.PullRequest };
            }
        }
    }
}
