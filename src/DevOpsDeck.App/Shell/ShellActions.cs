using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The window's own <c>--action</c> names and what each does (<see cref="Start"/>); every other name goes to the pane that
/// has the focus.
/// </summary>
/// <param name="shell">The window: its page, panes, side pane and palette.</param>
/// <param name="registry">The slices' pages.</param>
public sealed class ShellActions(MainWindowViewModel shell, FeatureRegistry registry)
{
    /// <summary>The <c>--action</c> prefix that types a comment into the confirm dialog: <c>comment:Checked the notes</c>.</summary>
    public const string CommentActionPrefix = "comment:";

    /// <summary>The <c>--action</c> prefix that adds an image file to the message shown, as dropping it does: <c>add-image:&lt;path&gt;</c>.</summary>
    public const string AddImageActionPrefix = "add-image:";

    /// <summary>The <c>--action</c> name that runs the open form's dry run (Deploy, Redeploy), as its Check button does.</summary>
    public const string CheckActionName = "check";

    /// <summary>The <c>--action</c> prefix that types into the open form's name box: <c>type-name:Prod</c>.</summary>
    public const string TypeNameActionPrefix = "type-name:";

    /// <summary>The <c>--action</c> name that opens what is suggested for the <c>@</c>, <c>#</c> or <c>!</c> at the end of the message typed.</summary>
    public const string MentionSuggestActionName = "mention-suggest";

    /// <summary>The <c>--action</c> name that inserts the selected suggestion; <c>mention-pick:&lt;name&gt;</c> that person, <c>mention-pick:#4101</c> that work item.</summary>
    public const string MentionPickActionName = "mention-pick";

    /// <summary>The <c>--action</c> name that searches all work items for the words after the <c>#</c> typed.</summary>
    public const string MentionSearchActionName = "mention-search";

    /// <summary>The <c>--action</c> name that switches an open message dialog between Write and Preview.</summary>
    public const string PreviewActionName = "preview";

    /// <summary>The <c>--action</c> name that keeps an open message dialog's text as a draft (Ctrl+S).</summary>
    public const string SaveDraftActionName = "save-draft";

    /// <summary>The <c>--action</c> prefix that shows a page, as its rail button does: <c>go:home</c>.</summary>
    public const string GoActionPrefix = "go:";

    /// <summary>The <c>--action</c> prefix that focuses a pane of the page shown: <c>focus:detail</c>, <c>focus:list</c>.</summary>
    public const string FocusActionPrefix = "focus:";

    /// <summary>The <c>--action</c> name that moves the detail pane's link cursor one link on, as j does there.</summary>
    public const string NextLinkActionName = "next-link";

    /// <summary>The <c>--action</c> name that opens the link under the focused pane's cursor, as Enter does there (beside).</summary>
    public const string OpenLinkActionName = "open-link";

    /// <summary>The <c>--action</c> prefix that opens an item beside the selection: <c>open-beside:workitem:4150</c>.</summary>
    public const string OpenBesideActionPrefix = "open-beside:";

    /// <summary>The <c>--action</c> name that moves the side pane's shown item to the main area, as Shift+Z does.</summary>
    public const string OpenInMainActionName = "open-in-main";

    /// <summary>The <c>--action</c> name that goes back one step from the item in the main area, as Esc does.</summary>
    public const string BackFromMainActionName = "back-from-main";

    /// <summary>The <c>--action</c> name that shows the item in the main area in its page's list ("Show in Pull requests").</summary>
    public const string ShowInListActionName = "show-in-list";

    /// <summary>The <c>--action</c> names that hide, show or toggle the list (Ctrl+B) and the side pane (Ctrl+Alt+B).</summary>
    public const string HideListActionName = "hide-list";

    /// <inheritdoc cref="HideListActionName"/>
    public const string ShowListActionName = "show-list";

    /// <inheritdoc cref="HideListActionName"/>
    public const string ToggleListActionName = "toggle-list";

    /// <inheritdoc cref="HideListActionName"/>
    public const string HideSideActionName = "hide-side";

    /// <inheritdoc cref="HideListActionName"/>
    public const string ShowSideActionName = "show-side";

    /// <inheritdoc cref="HideListActionName"/>
    public const string ToggleSideActionName = "toggle-side";

    /// <summary>Opens the command palette with the commands of what is shown then (both subjects), for a screenshot.</summary>
    public const string OpenPaletteActionName = "open-palette";

    /// <summary>
    /// The <c>--action</c> prefix that opens the palette (if it is closed) and types the text into its box, as pasting or
    /// typing does: <c>palette:!4760</c>, <c>palette:https://dev.azure.com/…</c> (a comma ends the action's text).
    /// </summary>
    public const string PaletteTextActionPrefix = "palette:";

    /// <summary>
    /// The <c>--action</c> prefix that opens the palette and searches Azure DevOps for the text, as Enter on the search row
    /// does: <c>palette-search:invoice</c>.
    /// </summary>
    public const string PaletteSearchActionPrefix = "palette-search:";

    /// <summary>The <c>--action</c> name that presses Enter in the open palette (<c>palette-enter</c>); <c>palette-enter:browser</c> is Shift+Enter.</summary>
    public const string PaletteEnterActionName = "palette-enter";

    /// <summary>The <c>--action</c> prefix that opens a level of the palette: <c>palette-level:all|pages|actions</c>.</summary>
    public const string PaletteLevelActionPrefix = "palette-level:";

    /// <summary>
    /// Starts a named action of the page shown (<c>--action approve</c>); false if it has none by that name.
    /// <c>comment:&lt;text&gt;</c> types the text into the comment field of the dialog shown, as the user would; nothing
    /// is sent (false when no dialog with a comment field is shown). <c>\n</c> in the text starts a new line.
    /// <c>add-image:&lt;path&gt;</c> adds an image file to that message; nothing is uploaded.
    /// <c>preview</c> switches a message dialog between Write and Preview, as Ctrl+Shift+P does. <c>focus:detail</c>
    /// and <c>focus:list</c> focus a pane of a page with a list and a detail pane, as Enter and Esc do; <c>next-link</c>
    /// moves the focused pane's link cursor, as j does there, and <c>open-link</c> opens the link under it, as Enter does;
    /// <c>open-beside:&lt;kind&gt;:&lt;id&gt;</c> opens an item in the side pane (<see cref="MainWindowViewModel.OpenBeside"/>), as a link does;
    /// <c>open-in-main</c> moves the side pane's shown item to the main area, <c>back-from-main</c> goes back one step and
    /// <c>show-in-list</c> shows it in its page's list;
    /// <c>hide-list</c>, <c>show-list</c>, <c>toggle-list</c>, <c>hide-side</c>, <c>show-side</c> and <c>toggle-side</c> hide
    /// or show a pane, as Ctrl+B and Ctrl+Alt+B do; <c>open-palette</c> opens the palette; <c>palette:&lt;text&gt;</c> types
    /// into it (a link or an id), <c>palette-search:&lt;text&gt;</c> searches Azure DevOps and <c>palette-enter</c> (<c>palette-enter:browser</c>) presses Enter (Shift+Enter) there. While the side pane has the focus,
    /// every other name goes to its tab's item (a key would); else to the page.
    /// </summary>
    public bool Start(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (shell.Services.InventedAzureCli?.Start(name, shell.Services) is { } done)
        {
            return done;
        }

        if (name.StartsWith(CommentActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!shell.Services.Actions.HasComment)
            {
                return false;
            }

            // "\n" in the text starts a new line, for a message of several paragraphs (a reply).
            shell.Services.Actions.Comment = name[CommentActionPrefix.Length..].Replace("\\n", "\n", StringComparison.Ordinal);
            return true;
        }

        if (name.StartsWith(AddImageActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (shell.Services.Actions is not { IsConfirming: true, Imaging.Images: { } images })
            {
                return false;
            }

            _ = images.AddAsync([ImageFile.FromPath(name[AddImageActionPrefix.Length..])]);
            return true;
        }

        // My work has its own, as it shows all of them too.
        if (name.StartsWith(MainWindowViewModel.HomeProjectAction, StringComparison.OrdinalIgnoreCase) && shell.CurrentPage is IPanePage { Projects: not null } ofOne)
        {
            return ofOne.ChooseProject(ProjectSwitch.NumberOf(
                name[MainWindowViewModel.HomeProjectAction.Length..], [.. shell.Services.Connection.Projects.Select(p => p.ProjectId)]));
        }

        if (shell.Services.Checkouts.Prompt.Current is { } link && link.Fill(name))
        {
            // The "Link a folder" dialog's folder, search and ticks, filled as a user would. Linking stays the user's.
            return true;
        }

        // "Send to Claude" is modal: nothing is started under it, and nothing presses its Open.
        if (shell.Services.Claude.Current is { } claude)
        {
            return claude.StartAction(name);
        }

        // So are "Replace the token" and "Change the project or team".
        if (shell.Services.ReplaceToken.IsOpen || shell.Services.ChangeProject.IsOpen)
        {
            return false;
        }

        if (shell.Services.Actions.PendingForm is { } form)
        {
            // A two-phase action's dialog (Deploy, Redeploy, Roll back) is open: its choices, its check and its name box,
            // filled as a user would. Nothing is sent: Confirm stays the user's.
            if (string.Equals(name, CheckActionName, StringComparison.OrdinalIgnoreCase))
            {
                if (!form.CheckCommand.CanExecute(null))
                {
                    return false;
                }

                form.CheckCommand.Execute(null);
                return true;
            }

            if (name.StartsWith(TypeNameActionPrefix, StringComparison.OrdinalIgnoreCase))
            {
                shell.Services.Actions.TypedName = name[TypeNameActionPrefix.Length..];
                return true;
            }

            if (form.Fill(name))
            {
                return true;
            }
        }

        if (string.Equals(name, MentionSuggestActionName, StringComparison.OrdinalIgnoreCase) && shell.Services.Actions.Typing is not null)
        {
            return shell.Services.Actions.SuggestMentions();
        }

        if (name.StartsWith(MentionPickActionName, StringComparison.OrdinalIgnoreCase) && shell.Services.Actions.Typing is not null)
        {
            var rest = name[MentionPickActionName.Length..];
            return shell.Services.Actions.PickMention(rest.StartsWith(':') ? rest[1..] : null);
        }

        if (string.Equals(name, MentionSearchActionName, StringComparison.OrdinalIgnoreCase) && shell.Services.Actions.Typing is not null)
        {
            return shell.Services.Actions.SearchMentions();
        }

        if (string.Equals(name, PreviewActionName, StringComparison.OrdinalIgnoreCase) && shell.Services.Actions.CanPreview)
        {
            shell.Services.Actions.TogglePreview();
            return true;
        }

        if (string.Equals(name, SaveDraftActionName, StringComparison.OrdinalIgnoreCase) && shell.Services.Actions.Drafting.SaveCommand.CanExecute(null))
        {
            shell.Services.Actions.Drafting.Save();
            return true;
        }

        if (name.StartsWith(GoActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (registry.FindPage(name[GoActionPrefix.Length..]) is not { } target || !registry.IsAvailableIn(target, shell.Services.Shown.Connection, shell.Services.Connection.Projects))
            {
                return false;
            }

            shell.NavigateTo(target.Key);
            return true;
        }

        if (name.StartsWith(FocusActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return FocusPane(name[FocusActionPrefix.Length..]);
        }

        if (name.StartsWith(OpenBesideActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return ItemRef.TryParse(name[OpenBesideActionPrefix.Length..], out var item) && shell.TryOpenBeside(item);
        }

        if (HideAction(name) is { } hide)
        {
            return hide();
        }

        if (MainAction(name) is { } main)
        {
            return main();
        }

        if (string.Equals(name, OpenPaletteActionName, StringComparison.OrdinalIgnoreCase))
        {
            shell.OpenPalette();
            return true;
        }

        if (name.StartsWith(PaletteLevelActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var level = name[PaletteLevelActionPrefix.Length..];
            if (!PaletteViewModel.IsLevelName(level))
            {
                return false;
            }

            var wasOpen = shell.Palette.IsOpen;
            if (!wasOpen)
            {
                shell.OpenPalette();
            }

            var opened = shell.Palette.OpenLevel(level);
            if (!opened && !wasOpen)
            {
                shell.Palette.Close();
            }

            return opened;
        }

        if (name.StartsWith(PaletteTextActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!shell.Palette.IsOpen)
            {
                shell.OpenPalette();
            }

            shell.Palette.Filter = name[PaletteTextActionPrefix.Length..];
            return true;
        }

        if (name.StartsWith(PaletteSearchActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!shell.Palette.IsOpen)
            {
                shell.OpenPalette();
            }

            return shell.Palette.EnterSearch(name[PaletteSearchActionPrefix.Length..]);
        }

        if (name.StartsWith(PaletteEnterActionName, StringComparison.OrdinalIgnoreCase)
            && name[PaletteEnterActionName.Length..] is "" or ":browser")
        {
            if (!shell.Palette.IsOpen || shell.Palette.Current is null)
            {
                return false;
            }

            shell.Palette.RunSelected(inBrowser: name.EndsWith(":browser", StringComparison.OrdinalIgnoreCase));
            return true;
        }

        // The focused pane's: the side pane's tab, the item in the main area, else the page's.
        IPanePage? tab = shell.Panes.IsSideFocused && shell.ShowsSidePane ? shell.SidePane : shell.Panes.IsMainFocused ? shell.SidePane.Main : null;
        var links = (tab ?? shell.CurrentPage as IPanePage)?.Links;
        if (string.Equals(name, NextLinkActionName, StringComparison.OrdinalIgnoreCase))
        {
            return links?.Move(1) == true;
        }

        if (string.Equals(name, OpenLinkActionName, StringComparison.OrdinalIgnoreCase))
        {
            return links?.OpenCurrent() == true;
        }

        return tab is not null ? tab.StartAction(name) : shell.CurrentPage is IActionPage page && page.StartAction(name);
    }

    // open-in-main, back-from-main, show-in-list; null for any other name.
    private Func<bool>? MainAction(string name)
    {
        bool Is(string action) => string.Equals(name, action, StringComparison.OrdinalIgnoreCase);
        var main = shell.SidePane.Main;
        return Is(OpenInMainActionName) ? () => shell.ShowsSidePane && shell.SidePane.Active is { } tab && main.Move(tab)
            : Is(BackFromMainActionName) ? () => Do(main.IsShown, main.Back)
            : Is(ShowInListActionName) ? () => Do(main.ShowInText is not null, main.ShowInList)
            : null;

        static bool Do(bool can, Action act)
        {
            if (can)
            {
                act();
            }

            return can;
        }
    }

    // hide-list, show-list, toggle-list, hide-side, show-side, toggle-side; null for any other name.
    private Func<bool>? HideAction(string name)
    {
        bool Is(string action) => string.Equals(name, action, StringComparison.OrdinalIgnoreCase);
        return Is(HideListActionName) ? () => shell.SetListHidden(true)
            : Is(ShowListActionName) ? () => shell.SetListHidden(false)
            : Is(ToggleListActionName) ? () => shell.SetListHidden(!shell.Panes.IsListHidden)
            : Is(HideSideActionName) ? () => shell.SetSideHidden(true)
            : Is(ShowSideActionName) ? () => shell.SetSideHidden(false)
            : Is(ToggleSideActionName) ? () => shell.SetSideHidden(!shell.Panes.IsSideHidden)
            : null;
    }

    // focus:list, focus:side while it has a tab, or focus:detail while something is selected (the detail pane shows nothing otherwise).
    private bool FocusPane(string pane)
    {
        if (shell.CurrentPage is not IPanePage page || !Enum.TryParse<Pane>(pane, ignoreCase: true, out var target)
            || (target == Pane.Detail && page.SubjectName is null && !shell.Panes.IsListHidden && !shell.Panes.IsItemInMain) || (target == Pane.Side && !shell.ShowsSidePane)
            || (target == Pane.List && (shell.Panes.IsListHidden || shell.Panes.IsItemInMain || !page.HasList)))
        {
            return false;
        }

        shell.Panes.EndExpansion();
        shell.Panes.Focus(target);
        return true;
    }
}
