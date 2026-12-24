namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// Opens an item beside the selection (the side pane): what a link in a detail pane calls (a linked work item, a
/// mention, a run's pull request). The window implements it (<c>INavigator.OpenBeside</c>); a detail view model reaches it
/// through its host (<c>IPullRequestDetailHost.Opener</c> and the others), never through the shell. Holds no Avalonia types.
/// </summary>
public interface IItemOpener
{
    /// <summary>
    /// Opens <paramref name="item"/> beside the selection and focuses it: an item already open shows its tab, and the item
    /// the detail pane shows (the list's selection) focuses the detail pane instead of opening a tab. Returns the tab shown,
    /// or null when no tab was shown (the selection, or a kind or id that cannot be opened: the footer's notice says why).
    /// </summary>
    IItemTab? OpenBeside(ItemRef item);

    /// <summary>
    /// The same for a link that knows its item's page in the browser: <paramref name="inBrowser"/> opens it, for an item
    /// this person may not see.
    /// </summary>
    IItemTab? OpenBeside(ItemRef item, Func<Task> inBrowser) => OpenBeside(item);

    /// <summary>
    /// Whether <paramref name="tab"/> is still the one shown beside (a follow-up such as opening a failed job applies only
    /// while it is: the user may have moved to another tab meanwhile). True when the opener does not know.
    /// </summary>
    bool IsShowing(IItemTab tab) => true;

    /// <summary>
    /// Shows a small picker of <paramref name="choices"/> (the window's palette, listing only them, with
    /// <paramref name="prompt"/> as its placeholder): Enter or a click runs one, Esc closes it. False when the opener has no
    /// picker (a pane built alone, as tests do): the caller then offers the choices another way.
    /// </summary>
    bool ShowChoices(string prompt, IReadOnlyList<ItemChoice> choices) => false;
}

/// <summary>One choice of a small picker (<see cref="IItemOpener.ShowChoices"/>): what it is, a quiet detail, and what it does.</summary>
/// <param name="Title">What it is: <c>Sprint 25</c>.</param>
/// <param name="Detail">A quiet note beside it: <c>starts Mon 28 Dec</c>.</param>
/// <param name="Run">What choosing it does.</param>
public sealed record ItemChoice(string Title, string Detail, Action Run);

/// <summary>How a link opens: beside through an <see cref="IItemOpener"/>, or in the browser.</summary>
public static class ItemLinks
{
    /// <summary>
    /// Opens <paramref name="item"/> beside through <paramref name="opener"/>; without one (a pane built alone, as tests
    /// do) the link opens in the browser as it did before the side pane, through <paramref name="inBrowser"/>.
    /// </summary>
    public static Task OpenAsync(IItemOpener? opener, ItemRef item, Func<Task> inBrowser)
    {
        ArgumentNullException.ThrowIfNull(inBrowser);
        if (opener is null)
        {
            return inBrowser();
        }

        opener.OpenBeside(item, inBrowser);
        return Task.CompletedTask;
    }
}

/// <summary>
/// One link of a detail pane to another item, as the shared <c>ItemLinkList</c> shows it: the kind's icon (in its colour),
/// what the item is ("Story 4110", "!4821", "#9132"), its title when known and a note ("parent", "waiting at Deploy to
/// Prod"). A click or Enter opens it beside; Ctrl+click and Shift+Enter run <paramref name="OpenInBrowser"/>.
/// </summary>
/// <param name="Ref">The item it opens.</param>
/// <param name="IconKey">The kind's icon (<c>Icon.Story</c>).</param>
/// <param name="IconColour">The icon's colour from data (a work item's type), or null for the neutral colour.</param>
/// <param name="Label">What the item is, as people write it.</param>
/// <param name="Title">Its title, or empty when not known without a request.</param>
/// <param name="Note">What it is to the pane's item ("parent", "its run"), or empty.</param>
/// <param name="OpenInBrowser">Opens it in the browser (through the action pipeline).</param>
public sealed record ItemLink(
    ItemRef Ref,
    string IconKey,
    Design.HexColour? IconColour,
    string Label,
    string Title,
    string Note,
    Func<Task> OpenInBrowser,
    string? Under = null)
{
    /// <summary>Whether its row stands in from the one it hangs under.</summary>
    public bool IsUnder => Under is not null;

    /// <summary>The row's tooltip and accessible name.</summary>
    public string ToolTip => (Title.Length > 0 ? $"{Label}: {Title}" : Label)
        + (Under is null ? string.Empty : $", under {Under}")
        + (Note.Length > 0 ? $" ({Note})" : string.Empty)
        + ". Opens beside; Ctrl+click opens it in the browser.";

    /// <summary>
    /// A link cursor over <see cref="ItemLink"/>s: Enter and a click open beside through <paramref name="opener"/> (the
    /// browser without one), Shift+Enter and Ctrl+click in the browser.
    /// </summary>
    public static Panes.LinkCursor Cursor(Func<IItemOpener?> opener)
    {
        ArgumentNullException.ThrowIfNull(opener);
        return new Panes.LinkCursor(
            value => value is ItemLink link ? ItemLinks.OpenAsync(opener(), link.Ref, link.OpenInBrowser) : Task.CompletedTask,
            value => value is ItemLink link ? link.OpenInBrowser() : Task.CompletedTask);
    }
}
