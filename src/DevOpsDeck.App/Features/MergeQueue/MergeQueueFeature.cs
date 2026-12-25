using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// Registers the "Merge queue" page (after Pull requests on the rail): the pull requests in the merge queue, in
/// order. It exists only for a connection whose profile has a merge queue (<c>mergeQueue.statusContext</c>), and the user
/// can turn it off in Settings › Pages; off or absent, it is left off the rail, the
/// palette and <c>--view</c>, and nothing is read for it. The pull request rows' own queue place is the pull request
/// slice's and stays either way.
/// </summary>
public static class MergeQueueFeature
{
    /// <summary>The page's key: <c>--view mergequeue</c>.</summary>
    public const string PageKey = "mergequeue";

    /// <summary>Whether <paramref name="connection"/> has the page: its profile has a merge queue status context.</summary>
    public static bool IsAvailable(ActiveConnection? connection) =>
        !string.IsNullOrWhiteSpace(connection?.Profile.MergeQueue?.StatusContext);

    /// <summary>Whether the user's settings leave the page on.</summary>
    public static bool IsSwitchedOn(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.MergeQueueOptions.ShowPage;
    }

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            PageKey,
            "Merge queue",
            KindIcons.MergeQueue,
            RailPlacement.Top,
            context => new MergeQueueViewModel(context.RequireConnection(), context.Services, context.Panes))
        {
            RequiresConnection = true,
            IsOfOneProject = true,
            Area = AccessArea.PullRequests,
            IsAvailable = IsAvailable,
            Needs = "a profile with a merge queue (mergeQueue.statusContext)",
            IsSwitchedOn = IsSwitchedOn,
            Switch = (settings, on) => settings with { MergeQueue = settings.MergeQueueOptions with { ShowPage = on } },
        });
        shell.AddView<MergeQueueViewModel>(() => new MergeQueueView());
        shell.AddPageCommands(PageKey, Commands);
    }

    // On this page only: the queue choice and the filter, then Make and Remove priority on the selection, when it is one
    // the action applies to.
    internal static IEnumerable<PaletteCommand> Commands(FeatureContext context)
    {
        if (context.Navigator.CurrentPage is not MergeQueueViewModel page)
        {
            yield break;
        }

        foreach (var choice in page.Panel.Queues.Where(q => !ReferenceEquals(q, page.Panel.SelectedQueue)).ToList())
        {
            var key = choice.Name is null ? "all" : choice.Key;
            var title = choice.Name is null ? "Merge queue: show all queues" : $"Merge queue: show only {choice.Key}";
            yield return new PaletteCommand(title, () => page.StartAction(MergeQueueViewModel.QueueAction + key))
            {
                Detail = $"{choice.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)} queued",
            };
        }

        foreach (var empty in page.Panel.Queues.Skip(1).Where(q => q.Count == 0).ToList())
        {
            var key = empty.Key;
            yield return new PaletteCommand($"Merge queue: forget the empty queue {key}", () => page.StartAction(MergeQueueViewModel.ForgetQueueAction + key))
            {
                Detail = "until a pull request joins it",
            };
        }

        yield return new PaletteCommand("Merge queue: filter by repository, branch, title, id or author", page.RequestFilterFocus) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
        if (page.Panel.IsFiltered)
        {
            yield return new PaletteCommand("Merge queue: clear the filter", () => page.StartAction(MergeQueueViewModel.ClearFiltersAction)) { Detail = "filter", IconKey = "Icon.Close" };
        }

        if (page.Panel.Detail.Selected is not { } row)
        {
            yield break;
        }

        foreach (var action in new[] { page.Panel.Detail.MakePriorityAction, page.Panel.Detail.RemovePriorityAction, page.Panel.Detail.QueueRunAction })
        {
            if (action.CanRun)
            {
                var name = action.Action.Name;
                yield return new PaletteCommand(action.Action.Title, () => page.StartAction(name)) { Detail = row.IdText, IconKey = action.Action.Icon };
            }
        }
    }
}
