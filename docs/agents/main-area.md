# An item in the main area

A side tab's item can take the page's list and detail area, and go back to the same place (`Shared/Items/MainItemViewModel`,
`SidePaneViewModel.Main`; `Shell/SidePane/MainItemView`). The page stays the page shown and the rail stays; its list is
only hidden. No page has code for it. The panes, their keys and the tabs are in [Shell, pane focus and the side
pane](shell-and-panes.md#side-pane).

- **Ways in**: Shift+Z, the button after the tabs, a double click on a tab, its right-click menu, and the palette ("Side
  pane: open Task 4150 in the main area"). Every kind of item tab, the help topics too.
- **Beside it** stands what the detail pane showed: the page's selection (`SidePaneViewModel.Selection`) is the first tab
  and is shown. With nothing selected there is no such tab, and the next item tab is shown, or nothing beside. Links in the
  item open beside, as everywhere.
- **The bar** above the item: `‹ Sprints` with Esc, which names what going back shows (the page, or the item that had the
  main area before), and `Show in Pull requests` at the right.
- **Back** (`Back`: Esc when nothing nearer uses it, the bar, Shift+Z) puts back the order of the tabs, the one shown and
  the focus. A pane whose place the move itself cost (wider, its content can be too short for it) gets it back; what was
  scrolled or opened since stays (`ScrollPlaces`). The list, its row, the hidden list and the saved widths were never changed. Tabs opened meanwhile
  stay, after the others; closed ones stay closed. Moving another tab over adds a step: the item before becomes the first
  tab, and is shown.
- **Leaving** (`Leave`): the rail, the palette's pages, a page's own palette commands and "Show in …" go back through every
  step first, so a page always comes back in the normal layout. Nothing of it is saved.
- **Closing** the item (Ctrl+W, its tab's × in a narrow window) goes back one step and closes it. Closing an item that had
  the main area before takes its step away. Close others and Close all are about the tabs beside, also from the item's own tab. A changed or lost
  connection leaves the main area and closes the tabs as always; a help topic stays, as a tab.
- **The cap**: the item counts in `MaxTabs` as it did beside, and is never the one closed for room.

**The selection's tab** follows the rules of the narrow window's, with these answers:

- j and k move links, in the item and in the selection beside. The list's selection cannot change while the list is
  hidden: moving an item over makes the row the user's own (`MoveSelection(0)`), so a refresh does not replace it.
- Ctrl+Tab goes round the strip with the selection's tab in it, and in a narrow window the item's own tab too.
- Ctrl+W on it is refused: it stays. Shift+Z on it goes back to the page.
- A list refresh updates it, and a row the refresh took away is kept as in the normal layout (`RowSelection.Kept`). When
  the page really has no selection any more its tab goes, and the first item tab is shown.

**Focus and keys**: to the router the item is the detail pane (`PaneKeyMap.BackTo`, `SidePaneViewModel.KeyMap`) and the
page's selection is the side pane (`SideKeyMap.IsSelection`), with the page's own keys (`PaneFocus.PageKeys`, set by
`ListKeyboard`). A page asks `PaneFocus.IsDetailFocused` for its own detail pane as before: it is true beside too.
`IsMainFocused` is the item. Esc and Shift+Z in it go
back one step (a held Esc too, wherever the focus went: `KeyRepeat.Spend`), Ctrl+W goes back and closes it, h and
Ctrl+B are refused with the reason, as are Alt+1 to Alt+5 (Ctrl+1 to Ctrl+3 are left alone). A full-page diff gives the focus to the pane it is in, the selection's too
(`PaneFocus.WindowPaneOf`). No kind maps Shift+Z
(`PaneKeysTests`); Z alone stays the full-page diff, and a text box keeps both. While an item
has the main area the window shows the one footer under all the panes (`MainFooter`), and the page's takes no room
(`PaneStage.FooterHidden`); the page's own kind keys are not in it.

**Reads**: none. The tab, its content and its view are the same objects, moved (`ItemViews` keeps the views of the tabs
shown and of those a step back shows), and a tab that stays on screen is not shown again (`SidePaneViewModel.Arrange`). It
is read, kept up and refreshed as beside: F5 reads the item, the selection and the lists. An item this person may not see
is explained as beside (`ItemRefusalView`, in both places), and a page that gets left out under an item gives it back first.

**"Show in …"** (`MainItemViewModel.ListPageOf`, `Shell/ItemListPages`): a page that lists a kind names it in
`PageDefinition.ListsKinds` and answers `IItemListPage.Lists` from the rows it shows, with its filters, and `SelectItem`.
Nothing is read to find out, so a page not opened since the start is not offered, nor one the connection leaves out
(`FeatureRegistry.IsAvailable`). Pull requests, Sprints (not the Plan view), Pipelines (the runs) and Deployments (the
approvals) answer; a help topic has no page.

**Layout** (`PaneLayout.Place`, a plain function; `MainWindow.LayOutMain`): the widths are those of a hidden list
(`PaneLayout.Compute` with `listHidden`), so it is wide from 932 px of window. Wide: the item in the page area, and in the
side column the side pane, or its strip with the page's detail pane under it. The page is moved there, not rebuilt. Narrow:
the strip over the page area, the item's tab first, and under it the item, the selection or the shown tab, by the focus.
Crossing the threshold changes only the drawing. A divider dragged meanwhile is not saved, and goes on the way back.

What must change together: `MainItemViewModel`, `SidePaneViewModel` (`Arrange`, `UpdateStrip`, `MoveTab`, `KeyMap`),
`MainItemViewModelTests` and `MainAreaTests`; the places: `PaneLayout.Place`, `PaneLayoutTests`, `MainWindow.LayOutMain`
and `MainAreaWindowTests`; the keys: `PaneKeys.Route`, `PaneKeysTests`, `PaneFooterHints`; a page that lists a kind:
`ListsKinds` and `IItemListPage`.
