using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What the window does when a project is removed (<c>ConnectionService.ProjectsChanged</c>); one added closes nothing. The first project, its
/// pages and its tabs stay. What is open of a project that is gone closes: it would go on reading, and store again what was
/// deleted with the project.
/// </summary>
internal static class RemovedProjects
{
    public static void Close(MainWindowViewModel shell, PaletteRecent recent)
    {
        static bool IsGone(SidePaneTab tab) => tab.Tab.Connection is { IsRemoved: true };
        var side = shell.SidePane;
        if (side.Main.Active is { } main && IsGone(main))
        {
            side.Main.Leave(show: false);
        }

        if (side.Tabs.Any(IsGone))
        {
            side.CloseAll(keep: t => !IsGone(t));
        }

        RemovedProject.Leave(shell.Services.Actions);
        recent.Leave(item => shell.Services.Connection.Of(item) is null);

        // A row may name an item of the project that is gone.
        shell.Palette.Close();
    }
}
