using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shell;

/// <summary>The command palette's entries for what the window shows now (<see cref="Build"/>).</summary>
/// <param name="shell">The window: its page, panes and side pane.</param>
/// <param name="registry">The slices' pages and commands.</param>
/// <param name="context">What the slices' commands are given.</param>
/// <param name="projects">The page's row of projects.</param>
/// <param name="recent">The items opened beside lately.</param>
/// <param name="lastShown">The pages shown, the last first.</param>
/// <param name="exit">Closes the app; null leaves Exit out.</param>
internal sealed class ShellCommands(
    MainWindowViewModel shell,
    FeatureRegistry registry,
    ProjectPages projects,
    FeatureContext context,
    PaletteRecent recent,
    List<string> lastShown,
    IAppExit? exit)
{
    /// <summary>The palette's command that closes the app.</summary>
    public const string ExitCommandTitle = "Exit";

    /// <summary>
    /// The palette's entries, each with its group, in the groups' order: a direct action's Undo, the subjects' commands (the
    /// list's selection and the side pane's tab, the focused pane's first), the items opened beside lately, the page's own
    /// (Refresh and the slice's <see cref="FeatureRegistry.AddPageCommands"/>), "Go to" for every page that exists for the
    /// connection, the panes' (the side pane's tabs, focus, hide and show), and the general ones (the slices'
    /// <see cref="FeatureRegistry.AddCommands"/> and, last, "Exit", also found as "quit" or "close", which closes the app
    /// with no dialog). What shows when the palette has just opened and while typing is <see cref="PaletteLayout"/>'s.
    /// Built only when the palette opens. A new group is one method here.
    /// </summary>
    public IReadOnlyList<PaletteCommand> Build() =>
    [
        .. UndoGroup(),
        .. SubjectGroups(),
        .. RecentGroup(),
        .. ThisPageGroup(),
        .. GoToGroup(),
        .. PanesGroup(),
        .. AppGroup(),
    ];

    private static IEnumerable<PaletteCommand> InGroup(PaletteGroup group, IEnumerable<PaletteCommand> commands, params string[] prefixes) =>
        commands.Select(c => c with { Group = group, Label = c.Label ?? Stripped(c.Title, prefixes) });

    // The title without a leading "<prefix>: " (or "Go to "), its first letter a capital; null when it has none of them.
    private static string? Stripped(string title, string[] prefixes)
    {
        var prefix = prefixes.FirstOrDefault(p => title.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        return prefix is null || title.Length == prefix.Length ? null : WordText.Capital(title[prefix.Length..]);
    }

    // A direct write's Undo, first: the toast's button without the mouse.
    private IEnumerable<PaletteCommand> UndoGroup()
    {
        var undos = shell.Services.Actions.PendingUndos;
        if (undos.Count == 0)
        {
            return [];
        }

        var commands = undos.Select(undo => new PaletteCommand($"Undo: {undo.Done ?? shell.Services.Actions.LastResult?.Message}", () => shell.Services.Actions.RunUndo(undo))
        {
            Keywords = "undo",
            QuickRank = 0,
        });
        return InGroup(new PaletteGroup(PaletteGroupKind.Undo, "Undo", "Icon.Undo"), [.. commands]);
    }

    // The items opened beside lately, but for those that are a subject now.
    private IEnumerable<PaletteCommand> RecentGroup()
    {
        var subjects = new List<ItemRef>(2);
        if (shell.CurrentPage is IPanePage { Subject: { } selected })
        {
            subjects.Add(selected.Ref);
        }

        subjects.AddRange(shell.ShownTabs().Select(t => t.Ref));

        var now = shell.Services.Time.GetUtcNow();
        var items = recent.Items.Where(i => !subjects.Contains(i.Ref));
        return InGroup(
            new PaletteGroup(PaletteGroupKind.Recent, "Recent", KindIcons.WorkItem),
            items.Select((item, at) => new PaletteCommand(item.Title, () => shell.OpenBeside(item.Ref))
            {
                Detail = PaletteRecent.Age(now - item.OpenedAt),
                IconKey = item.IconKey,
                IconColour = item.IconColour,
                Item = item.Ref,
                Keywords = "recent",
                QuickRank = at,
            }));
    }

    // Refresh and the page's own commands, under the page's name.
    private IEnumerable<PaletteCommand> ThisPageGroup()
    {
        if (shell.CurrentPageKey is null || registry.FindPage(shell.CurrentPageKey) is not { } page)
        {
            return [];
        }

        var commands = new List<PaletteCommand>();
        if (shell.CurrentPage is IRefreshable || shell.ShownTabs().Any())
        {
            commands.Add(new PaletteCommand("Refresh", shell.Refresh) { Shortcut = "F5", IconKey = "Icon.Refresh" });
        }

        if (shell.CanRefreshFocusedPane)
        {
            commands.Add(new PaletteCommand("Refresh focused pane", shell.RefreshFocusedPane) { Shortcut = "Shift+F5", IconKey = "Icon.Refresh" });
        }

        foreach (var source in registry.PageCommandSources(shell.CurrentPageKey))
        {
            // In a full-page diff, or with an item in the main area, a page's command acts on the list behind it: it shows
            // the page as it was first.
            commands.AddRange(shell.Panes.IsExpanded || shell.Panes.IsItemInMain ? source(context).Select(ShowingThePage) : source(context));
        }

        commands.AddRange(projects.Commands());

        // The Sprints page's two lists name themselves (Backlog: expand all).
        return InGroup(new PaletteGroup(PaletteGroupKind.ThisPage, $"This page: {page.Title}", page.IconKey), commands, $"{page.Title}: ", "Backlog: ");
    }

    // Every page the rail has; just opened, the ones not shown, the last visited first.
    private IEnumerable<PaletteCommand> GoToGroup()
    {
        var group = new PaletteGroup(PaletteGroupKind.GoTo, "Go to", KindIcons.Home) { AllTitle = "All pages…" };
        var pages = registry.AvailablePages(shell.Services.Shown.Connection, shell.Services.Connection.Projects).ToList();
        var commands = pages.Select((page, at) =>
        {
            var key = page.Key;
            var visited = lastShown.FindIndex(v => string.Equals(v, key, StringComparison.OrdinalIgnoreCase));
            var shown = string.Equals(key, shell.CurrentPageKey, StringComparison.OrdinalIgnoreCase);
            return new PaletteCommand($"Go to {page.Title}", () => shell.NavigateTo(key))
            {
                Shortcut = page.Shortcut,
                IconKey = page.IconKey,
                QuickRank = shown || page.Placement == RailPlacement.None ? null : visited >= 0 ? visited : pages.Count + at,
            };
        });
        // Going to a page leaves a full-page diff first, the page shown included.
        return InGroup(group, shell.Panes.IsExpanded ? commands.Select(LeavingFullPage) : commands, "Go to ");
    }

    // No pane commands in a full-page diff: the other panes are not on screen.
    private IEnumerable<PaletteCommand> PanesGroup() =>
        shell.CurrentPage is IPanePage page && !shell.Panes.IsExpanded
            ? InGroup(new PaletteGroup(PaletteGroupKind.Panes, "Panes", "Icon.Sidebar"), [.. MainAreaCommands(), .. SidePaneCommands(), .. ViewCommands(page)], SidePaneCommandPrefix, ViewCommandPrefix)
            : [];

    private IEnumerable<PaletteCommand> AppGroup()
    {
        var commands = registry.CommandSources.SelectMany(source => source(context)).ToList();
        commands.AddRange(shell.Services.LinkedProjects.Removable.Select(added =>
            new PaletteCommand(AddLinkedProject.RemoveTitle(added), () => _ = shell.Services.LinkedProjects.RemoveAfterAskingAsync(added)) { Keywords = "project", IconKey = "Icon.Close" }));
        if (exit is { } close)
        {
            commands.Add(new PaletteCommand(ExitCommandTitle, close.Close) { Keywords = "quit close", IconKey = "Icon.Close" });
        }

        return InGroup(new PaletteGroup(PaletteGroupKind.App, "App", KindIcons.Settings), commands);
    }

    /// <summary>The title prefix of the palette's commands that act on the side pane's tabs.</summary>
    public const string SidePaneCommandPrefix = "Side pane: ";

    /// <summary>The title prefix of the palette's commands that focus, hide or show a pane.</summary>
    public const string ViewCommandPrefix = "View: ";

    // The commands of each subject, the list's selection, the item in the main area and the side pane's shown tab, the focused pane's first,
    // each subject its own group. With two, each command's title is named by its subject ("!4821: approve",
    // "Task 4150: move to Active"), so two approves are never confused when searched; with one, the slices' titles stay. The
    // row drops the prefix either way (its heading says which). A command acts on the subject it names, whatever pane has
    // the focus; its key is shown only on the subject the keys reach now (the focused pane's).
    private IEnumerable<PaletteCommand> SubjectGroups()
    {
        if (shell.CurrentPage is not IPanePage page)
        {
            yield break;
        }

        var subjects = new List<(string Name, string? Title, string Icon, object Content, string Heading, string Place, bool KeysReach)>(3);
        if (page.SubjectContent is { } content && page.SubjectName is { } name)
        {
            var subject = page.Subject;
            subjects.Add((name, subject?.Title, subject?.IconKey ?? KindIcons.WorkItem, content, "Selected", "selection", !shell.Panes.IsSideFocused && !shell.Panes.IsItemInMain || shell.Panes.IsDetailFocused));
        }

        if (shell.SidePane.Main.Tab is { } main)
        {
            subjects.Add((main.Name, main.Title, main.IconKey, main.Content, "Main area", "main area", shell.Panes.IsMainFocused));
        }

        if (shell.ShowsSidePane && shell.SidePane.ActiveTab is { } tab)
        {
            subjects.Add((tab.Name, tab.Title, tab.IconKey, tab.Content, "Side pane", "side pane", shell.Panes.IsSideFocused));
        }

        subjects = [.. subjects.OrderByDescending(s => s.KeysReach)];

        // In a full-page diff only the subject on screen.
        if (shell.Panes.IsExpanded)
        {
            _ = subjects.RemoveAll(s => !s.KeysReach);
        }

        var named = subjects.Count > 1;
        foreach (var (subject, title, icon, detail, where, place, keysReach) in subjects)
        {
            var heading = title is { Length: > 0 } && !title.Contains(subject, StringComparison.Ordinal) ? $"{subject} {title}" : subject;
            var group = new PaletteGroup(PaletteGroupKind.Subject, $"{where}: {heading}", icon)
            {
                AllTitle = $"All actions on {subject}…",
                Subject = subject,
            };
            foreach (var source in registry.SubjectCommandSources)
            {
                foreach (var command in source(context, detail))
                {
                    var titled = named ? Named(command, subject, place, keysReach)
                        : keysReach ? command
                        : command with { Shortcut = null };
                    var rest = command.Title.IndexOf(": ", StringComparison.Ordinal);
                    yield return titled with { Group = group, Label = rest < 0 ? null : WordText.Capital(command.Title[(rest + 2)..]) };
                }
            }
        }
    }

    private PaletteCommand ShowingThePage(PaletteCommand command) => command with
    {
        Run = () =>
        {
            shell.Panes.EndExpansion();
            shell.SidePane.Main.Leave();
            command.Run();
        },
    };

    private PaletteCommand LeavingFullPage(PaletteCommand command) => command with
    {
        Run = () =>
        {
            shell.Panes.EndExpansion();
            command.Run();
        },
    };

    /// <summary>
    /// A subject's command named by its subject: <c>Pull request: approve</c> on !4821 becomes <c>!4821: approve</c> (the
    /// kind before the first ": " gives way to the subject; the old title stays findable), its detail says which pane.
    /// </summary>
    internal static PaletteCommand Named(PaletteCommand command, string subject, string place, bool keysReach)
    {
        var at = command.Title.IndexOf(": ", StringComparison.Ordinal);
        var rest = at >= 0 ? command.Title[(at + 2)..] : command.Title;
        return command with
        {
            Title = $"{subject}: {rest}",
            Detail = place,
            Keywords = string.Join(' ', new[] { command.Title, command.Detail, command.Keywords }.Where(w => !string.IsNullOrEmpty(w))),
            Shortcut = keysReach ? command.Shortcut : null,
        };
    }

    // The main area: the side pane's shown item to it, and from there back, to its page's list, or closed.
    private IEnumerable<PaletteCommand> MainAreaCommands()
    {
        var main = shell.SidePane.Main;
        if (main.Active is { } moved)
        {
            yield return new PaletteCommand($"{ViewCommandPrefix}back to {main.BackText}", main.Back)
            {
                Shortcut = shell.Panes.IsMainFocused ? "Esc" : null,
                Keywords = "main area",
            };
            if (main.ShowInText is { } text)
            {
                yield return new PaletteCommand($"{ViewCommandPrefix}{char.ToLowerInvariant(text[0])}{text[1..]}", main.ShowInList) { Keywords = moved.Tab.Name };
            }

            yield return new PaletteCommand($"{ViewCommandPrefix}close {moved.Tab.Name}", main.Close)
            {
                Shortcut = shell.Panes.IsMainFocused ? "Ctrl+W" : null,
                Keywords = "close tab main area",
            };
        }

        if (shell.ShowsSidePane && shell.SidePane.Active is { } active)
        {
            yield return new PaletteCommand($"{SidePaneCommandPrefix}open {active.Tab.Name} in the main area", () => main.Move(active))
            {
                Shortcut = shell.Panes.IsMainFocused || shell.SidePane.ShowsSelection ? null : "Shift+Z",
                Keywords = "move tab maximise",
            };
        }
    }

    // The side pane's tabs, while it is shown: next and previous, close, close the others, close all.
    private IEnumerable<PaletteCommand> SidePaneCommands()
    {
        if (!shell.ShowsSidePane)
        {
            yield break;
        }

        if (shell.SidePane.StripTabs.Count > 1)
        {
            yield return new PaletteCommand(SidePaneCommandPrefix + "next tab", () => MoveTab(1)) { Shortcut = "Ctrl+Tab" };
            yield return new PaletteCommand(SidePaneCommandPrefix + "previous tab", () => MoveTab(-1)) { Shortcut = "Ctrl+Shift+Tab" };
        }

        if (shell.SidePane.Active is not { } active)
        {
            yield break;
        }

        yield return new PaletteCommand($"{SidePaneCommandPrefix}close {active.Tab.Name}", () => shell.SidePane.Close(active))
        {
            Shortcut = shell.Panes.IsSideFocused ? "Ctrl+W" : null,
            Keywords = "close tab",
        };
        if (shell.SidePane.Count > 1)
        {
            yield return new PaletteCommand(SidePaneCommandPrefix + "close other tabs", () => shell.SidePane.CloseOthers(active));
        }

        yield return new PaletteCommand(SidePaneCommandPrefix + "close all tabs", () => shell.SidePane.CloseAll());
    }

    private void MoveTab(int delta)
    {
        shell.Panes.EndExpansion();
        if (shell.SidePane.MoveTab(delta) is { } to)
        {
            shell.Panes.Focus(to);
        }
    }

    // Focusing a pane shown, and hiding or showing the list and the side pane, on a page with a list and a detail pane.
    private IEnumerable<PaletteCommand> ViewCommands(IPanePage page)
    {
        // A page without a list (Settings) has no list commands, and no view command at all while nothing is open beside it.
        if (!page.HasList && !shell.Panes.IsItemInMain)
        {
            foreach (var command in PageViewCommands())
            {
                yield return command;
            }

            yield break;
        }

        var selected = page.SubjectName is not null;
        var focused = shell.Panes.Focused;
        if (shell.Panes.IsItemInMain)
        {
            // The list waits behind the item: only the main area and the side pane are there to go to.
            if (focused == Pane.Side)
            {
                yield return new PaletteCommand(ViewCommandPrefix + "focus the main area", () => shell.Panes.Focus(Pane.Detail)) { Shortcut = "h" };
            }
            else if (shell.ShowsSidePane)
            {
                yield return new PaletteCommand(ViewCommandPrefix + "focus the side pane", () => shell.Panes.Focus(Pane.Side)) { Shortcut = "l" };
            }

            if (SideToggleCommand() is { } side)
            {
                yield return side;
            }

            yield break;
        }

        if (focused != Pane.List && !shell.Panes.IsListHidden)
        {
            yield return new PaletteCommand(ViewCommandPrefix + "focus the list", () => shell.Panes.Focus(Pane.List))
            {
                Shortcut = focused == Pane.Detail ? "Esc" : null,
            };
        }

        if (focused != Pane.Detail && (selected || shell.Panes.IsListHidden))
        {
            yield return new PaletteCommand(ViewCommandPrefix + "focus the detail pane", () => shell.Panes.Focus(Pane.Detail))
            {
                Shortcut = focused == Pane.List ? "Enter" : "h",
            };
        }

        if (focused != Pane.Side && shell.ShowsSidePane)
        {
            yield return new PaletteCommand(ViewCommandPrefix + "focus the side pane", () => shell.Panes.Focus(Pane.Side))
            {
                Shortcut = focused == Pane.Detail ? "l" : null,
            };
        }

        yield return shell.Panes.IsListHidden
            ? new PaletteCommand(ViewCommandPrefix + "show the list", () => shell.SetListHidden(false)) { Shortcut = "Ctrl+B" }
            : new PaletteCommand(ViewCommandPrefix + "hide the list", () => shell.SetListHidden(true)) { Shortcut = "Ctrl+B" };
        if (SideToggleCommand() is { } toggle)
        {
            yield return toggle;
        }
    }

    // The view commands of a page without a list: focus the page or the side pane, hide or show the side pane; none
    // while nothing is open beside it.
    private IEnumerable<PaletteCommand> PageViewCommands()
    {
        if (!shell.SidePane.HasTabs)
        {
            yield break;
        }

        var focused = shell.Panes.Focused;
        if (focused == Pane.Side)
        {
            yield return new PaletteCommand(ViewCommandPrefix + "focus the page", () => shell.Panes.Focus(Pane.Detail)) { Shortcut = "h" };
        }
        else if (shell.ShowsSidePane)
        {
            yield return new PaletteCommand(ViewCommandPrefix + "focus the side pane", () => shell.Panes.Focus(Pane.Side)) { Shortcut = "l" };
        }

        yield return SideToggleCommand()!;
    }

    private PaletteCommand? SideToggleCommand() =>
        !shell.SidePane.HasTabs ? null
        : shell.Panes.IsSideHidden
            ? new PaletteCommand(ViewCommandPrefix + "show the side pane", () => shell.SetSideHidden(false)) { Shortcut = "Ctrl+Alt+B" }
            : new PaletteCommand(ViewCommandPrefix + "hide the side pane", () => shell.SetSideHidden(true)) { Shortcut = "Ctrl+Alt+B" };
}
