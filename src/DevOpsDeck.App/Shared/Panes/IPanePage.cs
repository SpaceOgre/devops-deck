namespace DevOpsDeck.App.Shared.Panes;

/// <summary>
/// A page with a list and a detail pane, as the key router (<see cref="PaneKeys.Apply"/>) sees it: its focus, its
/// selection and the detail pane's links. Home and the Pull requests page implement it; Settings too, as a page without a
/// list (<see cref="HasList"/>). Holds no Avalonia types.
/// </summary>
public interface IPanePage
{
    /// <summary>The window's pane focus.</summary>
    PaneFocus Panes { get; }

    /// <summary>What the keys act on, as the footer and the notices name it (<c>!4821</c>, <c>Task 4102</c>); null when nothing is selected.</summary>
    string? SubjectName { get; }

    /// <summary>
    /// The selected row as a tab names it (its id, title, icon and state), or null when nothing is selected: the side
    /// pane's selection tab in a narrow window. A page raises <c>PropertyChanged</c> for it when the selection changes.
    /// </summary>
    IPaneSubject? Subject => null;

    /// <summary>
    /// The user opened the selected item (a notification's click, a link, the palette): it is theirs from now on, so a list
    /// that answers later does not select its first row instead. A page with a list does it (<c>RowSelection.Claim</c>).
    /// </summary>
    void ClaimSelection()
    {
    }

    /// <summary>
    /// The selection's detail view model (the slice's: the type a side pane tab's content is, such as
    /// <c>PullRequestDetailViewModel</c>), whose commands the palette lists, named by <see cref="SubjectName"/> beside the
    /// side pane tab's; null when nothing is selected.
    /// </summary>
    object? SubjectContent => null;

    /// <summary>Moves the selection by <paramref name="delta"/> rows; returns the new row (for the view to focus), or null.</summary>
    object? MoveSelection(int delta);

    /// <summary>
    /// Up (-1) or Down (+1) with the list focused: as <see cref="MoveSelection"/> (the default), or to the line above or below
    /// where a line of the list holds several rows (the Deployments page's cards), whose rows j and k still walk one by one.
    /// </summary>
    object? MoveLine(int delta) => MoveSelection(delta);

    /// <summary>The detail pane's links on what it shows now (the link cursor), or null when it has none.</summary>
    IPaneLinks? Links { get; }

    /// <summary>Starts a named action on the selection; false when unknown or not possible.</summary>
    bool StartAction(string name);

    /// <summary>
    /// Whether the page has a list (true, the default). A page without one (Settings) is all detail pane: it shows the side
    /// pane beside it, and of the router's keys only the side pane's apply there (l, F6, Ctrl+Tab, Ctrl+W, Ctrl+Alt+B); every
    /// other key stays the page's own controls'.
    /// </summary>
    bool HasList => true;

    /// <summary>
    /// Left (-1) or Right (+1) with the list focused: closes or opens the selected row's children, or moves to its parent
    /// or first child, where the list folds (the Backlog view's stories), or moves within a line of several rows (the
    /// Deployments page's cards); false (the default) leaves the key to the list.
    /// </summary>
    bool FoldSelection(int direction) => false;

    /// <summary>
    /// Alt+Up (-1), Alt+Down (+1), Alt+Home (<see cref="int.MinValue"/>) or Alt+End (<see cref="int.MaxValue"/>): moves
    /// the selected row's place in its list, where the page has an order of its own (the Backlog view); false (the
    /// default) leaves the key.
    /// </summary>
    bool MoveRow(int places) => false;

    /// <summary>
    /// The page's views, where it has more than one: tabs in its toolbar's title place, chosen with Ctrl+1 to Ctrl+3 from
    /// any pane; null (the default) for a page with one view.
    /// </summary>
    PageViews? Views => null;

    /// <summary>
    /// The window's row of projects (<see cref="PaneFocus.Projects"/>) on a page that shows one project at a time; null (the
    /// default) on a page that is of no project, or shows several.
    /// </summary>
    ProjectSwitch? Projects => null;

    /// <summary>
    /// How many choices the page has of which projects it shows (all of them, and each alone): Alt+1 and up choose one from
    /// any pane, but not from a text box (Option with a digit types on a Mac). 0 with one project.
    /// </summary>
    int ProjectChoices => Projects?.Count ?? 0;

    /// <summary>Makes choice <paramref name="number"/> (from 1) of <see cref="ProjectChoices"/>; false when there is none.</summary>
    bool ChooseProject(int number) => Projects?.Choose(number) == true;
}

/// <summary>The openable links of a detail pane, walked by a cursor (j/k) and opened with Enter.</summary>
public interface IPaneLinks
{
    /// <summary>How many links there are; 0 when none.</summary>
    int Count { get; }

    /// <summary>What one of them is, in a notice: <c>link</c>.</summary>
    string Noun => "link";

    /// <summary>Moves the cursor by <paramref name="delta"/> links (from none: down to the first, up to the last); false without links.</summary>
    bool Move(int delta);

    /// <summary>Opens the link under the cursor; false when the cursor is on none.</summary>
    bool OpenCurrent();

    /// <summary>Opens the link under the cursor in the browser (Shift+Enter); the links that open in the browser anyway open as Enter does.</summary>
    bool OpenCurrentInBrowser() => OpenCurrent();

    /// <summary>
    /// Esc in the pane, before it moves the focus: closes what the pane opened over its content (a file's diff) and
    /// returns true; false (the default) lets Esc leave the pane.
    /// </summary>
    bool Back() => false;

    /// <summary>
    /// Left (-1) or Right (+1) on links that are a tree (the file tree): collapses or expands the row under the cursor, or
    /// moves to its folder or first child; false (the default, and where there is nowhere to go) leaves the key to the
    /// focused control.
    /// </summary>
    bool Fold(int direction) => false;
}
