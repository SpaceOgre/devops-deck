using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// Registers the "Releases" page (after Sprints on the rail), which exists only for a connection whose profile has
/// <c>versioning</c>: otherwise it is absent from the rail, the palette and <c>--view</c>. Its version commands (open,
/// copy, open a work item beside) are subject commands on the version pane; it has no page commands of its own beyond
/// Refresh.
/// </summary>
public static class ReleasesFeature
{
    /// <summary>The page's key: <c>--view releases</c>.</summary>
    public const string PageKey = "releases";

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            PageKey,
            "Releases",
            KindIcons.Release,
            RailPlacement.Top,
            context => new ReleasesViewModel(context.RequireConnection(), context.Services, context.Panes))
        {
            RequiresConnection = true,
            IsOfOneProject = true,
            Area = AccessArea.Releases,
            IsAvailable = IsAvailable,
            Needs = "a profile with a versioning section",
        });
        shell.AddView<ReleasesViewModel>(() => new ReleasesView());
        shell.AddSubjectCommands(SubjectCommands);
        shell.AddView<VersionTagForm>(() => new VersionTagFormView());
        shell.AddPageCommands(PageKey, PageCommands);
    }

    /// <summary>Whether the page exists for <paramref name="connection"/>: its profile has <c>versioning</c>.</summary>
    public static bool IsAvailable(Shared.Connection.ActiveConnection? connection) => connection?.Profile.HasVersioning == true;

    private static IEnumerable<PaletteCommand> PageCommands(FeatureContext context)
    {
        if (context.Navigator.CurrentPage is ReleasesViewModel page)
        {
            yield return new PaletteCommand("Releases: new tag…", () => page.StartAction(ReleasesViewModel.NewTagAction)) { IconKey = KindIcons.Release };
        }
    }

    // The selected version's commands, while the version pane is the subject: its actions, then its work items beside.
    internal static IEnumerable<PaletteCommand> SubjectCommands(FeatureContext context, object content)
    {
        if (content is not ReleaseDetailViewModel { Selected: { } row } detail || !IsAvailable(detail.Connection))
        {
            yield break;
        }

        // Tagging only for a version that can be: most are tagged already.
        foreach (var action in ReleaseActions.All.Where(a => a != ReleaseActions.Tag || detail.TagAction.CanRun))
        {
            yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Detail = row.Name, Shortcut = action.Shortcut }.For(action, detail.CanStart(action.Name));
        }

        foreach (var link in detail.Links.Items.Select(i => i.Value).OfType<Shared.Items.ItemLink>())
        {
            var item = link.Ref;
            yield return new PaletteCommand($"Version: open {link.Label} beside", () => context.Navigator.OpenBeside(item)) { Detail = link.Title, IconKey = KindIcons.For(item.Kind) };
        }
    }
}
