# Library

The Pipelines page's third view (`Features/Pipelines/Library/`): the project's variable groups, a group's variables, a
filter that finds both, and Copy. It only reads. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

## Names and values are sensitive

Also when they are not marked secret. This binds every change here:

- **In memory only.** `LibraryLists` gives its source no JSON type, so [the snapshot store](platform.md) is never read or
  written for it. Nothing of a group goes to settings, a draft, a toast, the palette's Recent or a text for Claude.
- **Not in the log**: the records' `ToString` names an id or nothing, in the client's DTOs and the view's models alike.
- **A secret is dropped when it is read** (`LoadLibrary`): a value that came with one all the same is not kept, so nothing later
  can show, find or copy it. Every variable of a Key Vault group is a secret.
- A toast says "Copied the value", never which or what: the row says "Copied" until the cursor leaves it. The palette names
  groups, never variables.

`LibraryViewTests.Nothing_of_a_variable_is_on_disk_in_the_log_or_in_a_toast` reads the data folder and the log for them.

## What is read, and when

`GET {project}/_apis/distributedtask/variablegroups?$top=100&queryOrder=idDescending` (`VariableGroupsClient`), page by page
to `LoadLibrary.MaxGroups` (1,000) and one more, which only says that there are more: a line then says "Showing the newest
1,000". The answer has every variable, so a group's pane reads nothing. It is read when the view is shown, on F5 and every
five minutes while it is shown. The view holds its lease only then, so nothing is read in the background.

## The view

- **A row** says how many variables and when it was changed (`11 · 3d`). A group that differs says how instead of when:
  `Key Vault · 6`, `other projects too · 4` (`isShared`, or a project reference that is not this project). The tooltip and the
  pane say everything.
- **The filter**: every word must be in the group's name, or in a variable's name or value, ignoring case. What stands in place
  of a value is not found. The pane marks what matched.
- **The pane** is a table with a cursor (`LinkCursor` over `LibraryVariableRow`). j/k or a click moves it. Enter and Ctrl+C copy
  the value under it; a value that cannot be copied says why in the footer. Shift+Enter opens the group in the browser. Names
  and values can be selected as text. Another group is shown from its top.
- **Nobody copies from what they did not choose.** The cursor goes to the first match when the filter or the group changes, never
  on a refresh; when its variable is gone it is on none. A group the person picked, or whose pane has the keyboard, is kept when a
  refresh takes it out ([Selection](../../AGENTS.md#adding-a-list-slice)).
- **A refresh draws only what changed**: rows and their cursor items are kept by name and updated in place, so the scrolling and
  a text selection stay. The table is virtualised, as a group can have thousands of variables.
- **`copy-id` is the Ctrl+C key**, whose meaning depends on the pane: the value under the cursor, or in the list the group's name.
  What is called "copy name" is `copy-name`, always the group's; so is the row menu's (`ICopiedByName`).
- **Copy**: the value, the variable's name, the group as `name=value` lines, the group's name and its link. A value that is not
  known, or has line breaks, is no line, and the toast says how many were left out. `O` opens it in the browser.
- **Words of the footer**: the rows are not links, so the page gives `PaneFooter.LinkWords` ("variables", "copy value"), and
  `LinkCursor.Noun` for the notice when none is chosen. A page without them shows "links" and "beside" as before.
- **The palette**, while the view is shown: "Variable group: …" selects one, also one the filter hides.
- **No name says anything**: a group called "Production" is a group like any other.

## Without access

`AccessArea.Library` is a view, not a page: refused, the Pipelines page is without its tab (`PipelinesFeature.IsLibraryLeftOut`),
and the footer says so once if it was the view shown last. The tab goes and comes in place: a 401 is known only after a second
request, when the person may be reading a run. That choice stays saved, so the page opens on the view again when the access is
back, but never under someone who looks at another. The scope Variable Groups (Read) is optional, so a token without it leaves the view out too: see
[When something is left out](limited-access.md#when-something-is-left-out).

## Fixtures and tests

`tools/fixtures/make_library.py` writes `fixtures/default/library/`; `make_other_team.py` uses its functions.
`VariableGroupsClientTests`, `LibraryRulesTests`, `LibraryViewTests`, `LibraryWindowTests`; a stop in `OtherTeamTour`.

## What is documented and assumed

- [Documented](https://learn.microsoft.com/rest/api/azure/devops/distributedtask/variablegroups/get-variable-groups?view=azure-devops-rest-7.1):
  the read, its scope `vso.variablegroups_read`, `$top`, `continuationToken`, the order, the fields, and that a secret comes with
  `"value": null`.
- Assumed: the next page's token comes in the `x-ms-continuationtoken` header, as elsewhere; `type` is `Vsts` or `AzureKeyVault`
  (any other is shown as the first); the project references may be left out of the list; the web address of a group
  (`LibraryActions.WebAddress`, for the browser and Copy link); that a
  token without the scope is answered 401; and that a person who may see no group gets an empty list, which leaves nothing out.
- Nothing here has been tried against Azure DevOps.
