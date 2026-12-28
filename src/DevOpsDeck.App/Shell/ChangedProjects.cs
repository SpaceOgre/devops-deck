using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What the window closes when the projects change (<see cref="ConnectionService.ProjectsChanged"/>): what is open of a project
/// that was removed, which would go on reading and store again what was deleted with it, or of one whose connection was
/// replaced (its team profile), which would go on with the profile before. Nothing of any other project.
/// </summary>
internal static class ChangedProjects
{
    /// <summary>Closes it, but for the pages, which the caller drops for the project returned; null when nothing goes.</summary>
    public static ProjectKey? Close(MainWindowViewModel shell, PaletteRecent recent, ProjectsChange change) => change switch
    {
        ProjectsChange.Added or ProjectsChange.FollowChanged => null,
        ProjectsChange.Removed(var removed) => CloseRemoved(shell, recent, removed.Key),
        ProjectsChange.Replaced(_, var now) => CloseReplaced(shell, now.Key),
    };

    private static ProjectKey CloseRemoved(MainWindowViewModel shell, PaletteRecent recent, ProjectKey project)
    {
        CloseTabs(shell.SidePane, project);
        RemovedProject.Leave(shell.Services.Actions);
        recent.Leave(item => shell.Services.Connection.Of(item) is null);

        // A row may name an item of the project that is gone.
        shell.Palette.Close();
        return project;
    }

    // What was made with the connection before must not be sent or opened with it.
    private static ProjectKey CloseReplaced(MainWindowViewModel shell, ProjectKey project)
    {
        CloseTabs(shell.SidePane, project);
        shell.Services.Actions.ForgetUndo();
        shell.Palette.Close();
        return project;
    }

    private static void CloseTabs(SidePaneViewModel side, ProjectKey project)
    {
        bool IsGone(SidePaneTab tab) => tab.Tab.Connection?.Key == project;
        if (side.Main.Active is { } main && IsGone(main))
        {
            side.Main.Leave(show: false);
        }

        if (side.Tabs.Any(IsGone))
        {
            side.CloseAll(keep: t => !IsGone(t));
        }
    }
}
