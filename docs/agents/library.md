# Library

The Pipelines page's third view (`Features/Pipelines/Library/`): the project's variable groups, a group's variables, a
filter that finds both, Copy, and Edit. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

## Names and values are sensitive

Also when they are not marked secret. This binds every change here:

- **In memory only.** `LibraryLists` gives its source no JSON type, so [the snapshot store](platform.md) is never read or
  written for it. Nothing of a group goes to settings, a draft, a toast, the palette's Recent or a text for Claude.
- **Not in the log**: the records' `ToString` names an id or nothing, in the client's DTOs and the view's models alike.
- **A secret is dropped when it is read** (`LoadLibrary`): a value that came with one all the same is not kept, so nothing later
  can show, find or copy it. Every variable of a Key Vault group is a secret.
- **A secret that is typed** shows as dots, cannot be copied, is `***` in the technical details and "not shown" in the review, and is
  let go of as soon as the save is sent (`EditGroupRow.ForgetSecret`) or the dialog closes. After a save that failed it is typed again.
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
- **Over [all projects](projects.md#a-page-over-all-projects)** each project's groups have a heading that names it, and a group
  is edited in its own project. A shared group is in the list of each project that has it.
- **The palette**, while the view is shown: "Variable group: …" selects one, also one the filter hides.
- **No name says anything**: a group called "Production" is a group like any other.

## Editing a group

`Edit…` (Shift+E): `GroupEditing` reads the group, `EditGroupForm` is the dialog, `EditVariableGroup.SaveAsync` the save,
`GroupState` and `GroupEditRules` the rules. A save replaces the **whole** group, for every project that has it, and Azure DevOps
tests no revision. So:

- **What goes back is what was just read**, as JSON (`JsonObject`), with only this person's changes in it: unknown fields, every
  project reference and an untouched secret's `null` too. Never build the body from the app's own records.
- **A group that is not wholly understood is not edited** (`GroupState.Read`): another `type`, another form, two names that differ
  by case alone, a value that is no text. The dialog then says why and opens the browser.
- **Nobody may make up a project reference.** A project left out of what is sent loses the group. So the group is edited only when
  the answer names this project, every other one the list named (`GroupProjects`), and two at least when it says `isShared`. An
  answer without any, as Microsoft's sample of this read is, is a form the app does not know.
- **Who gets it** is said from the group just read, never from the list, and the review of a shared group says not to save when a
  project that uses it is not named; a change of the projects is among theirs in a conflict.
- **Names are found by their exact spelling** (`VariableGroupsClient.Exact`): a name changed in case alone is a change.
- **It is read again right before the PUT.** Any difference (`IsSameAs`: everything but how people are described) stops it, and
  the dialog shows theirs. "Put mine on top of theirs" lays the changes, not the values the person merely saw, on the new state
  (`Rebase`); what both changed is asked one by one, with nothing chosen beforehand; then the review comes again.
- **What cannot be closed**: a change made between that read and the PUT is overwritten. Azure DevOps has no way to refuse it.
- **The PUT is sent once**: not after a 503, not after a 429 (after its wait the read before it is old), not to a redirect. Its
  answer is compared with everything that was sent but who changed it and when (`NotAsSent`), else the group is read and compared.
  A notice names the kind of difference, never a variable.
- **No answer**: the group is read. There: saved. As it was: "not there yet", as it may still arrive. Neither: the change is shown,
  and said to be perhaps one's own. Not read: "may have been saved". The form remembers what was sent (`_unanswered`), without
  secrets' values, until a read shows it, and never calls it somebody else's. The next Save then says that it is saved, or shows what
  is wanted different **from what was sent** (`UnansweredSave.Onward`): an undo is an edit back with the old value, a new name goes on
  from the one sent, and what no edit can do is named. When somebody else changed the group too, what was undone is asked as any other
  clash (`UnansweredSave.WithUndone`). Whether a secret that is there has the person's value cannot be read, and the app says so. Nothing is sent again until the person saves again, which reads first.
- **A variable they removed and "Mine" puts back** is all it was, with the change on it (`VariableEdit.Add.From`).
- **A variable that both renamed** stays one: the same name is no change, another is asked. So is one I remove that is there under
  another name with the same value (`RenamedTo`; two such are not guessed between).
- **When nothing more can be saved here** (saved but not as sent, or only in the browser now) the dialog stays and lists the changes,
  to copy (`LeftRows`).
- **Another connection meanwhile**: the dialog does not come back for the old one (`ActionForm.AskedAsync`, for every form).
- **No Undo**, as the old values are gone: the review says so and can be copied, without secrets. The copy is the only record of
  the old values, so it has them exactly (`GroupDifference.ToCopy`), not with the marks the dialog shows.
- **Rights**: `actionFilter=manage` is asked beside the first list and again on F5, not after a save; only ids are read of it. Not in
  the answer: Edit is off, with the reason. No answer, an answer with no group at all (which may be the token's: a guess), or a
  group that came later: not known, so Edit is there and a refusal says what is needed. The scope
  is Variable Groups (Read, create & manage), optional; a save is what tells that the token has it (`WriteScopes`).
- Azure DevOps's own words of a refusal are only in the dialog: they may name a variable.
- A new name or description of the group follows in this project's reference, unless that says something else than the group; other
  projects keep theirs, and the review says so.
- A plain variable can become a secret, never the other way. Its old value is then the secret: the review, its copy and a conflict
  say "its value, not shown", and its box is empty, which keeps it (`EditGroupRow.TypingReplaces` for one typed before). A value keeps its line breaks and spaces: the note under it and the
  marks in the review show them. A box of one line takes line breaks when a text with them is pasted. A name with characters that cannot be seen says so.
- **Only the rows in view are made**, so Tab and Shift+Tab go from row to row in the view (`EditGroupFormView`), which brings the
  next one into view; the row with the keyboard stays made when it is scrolled away. A row that goes gives the keyboard to the next.
- Closing drops what was typed: Esc asks once. It is never kept as a draft.

### Groups with secrets

`GroupState.AreSecretsKept` is **off**, and such a group is edited in the browser, also when a secret came in while the dialog was
open. That a secret sent back as `null` keeps its value is not documented; if it does not, a save empties every secret of the
group, and nothing can show it afterwards. Turn it on only after a person has tried it on a test group with a pipeline that compares
the secret's hash. The rules for it are written and tested both ways (`GroupEditRulesTests`).

## Without access

`AccessArea.Library` is a view, not a page: refused, the Pipelines page is without its tab (`PipelinesFeature.IsLibraryLeftOut`),
and the footer says so once if it was the view shown last. The tab goes and comes in place: a 401 is known only after a second
request, when the person may be reading a run. That choice stays saved, so the page opens on the view again when the access is
back, but never under someone who looks at another. The scope Variable Groups (Read) is optional, so a token without it leaves the view out too: see
[When something is left out](limited-access.md#when-something-is-left-out).

## Fixtures and tests

`tools/fixtures/make_library.py` writes `fixtures/default/library/`; `make_other_team.py` uses its functions.
`VariableGroupsClientTests`, `LibraryRulesTests`, `LibraryViewTests`, `LibraryWindowTests`; `GroupEditRulesTests`,
`EditVariableGroupTests`, `EditGroupWindowTests`; two stops in `OtherTeamTour`.

To edit: 21 (no secret; a value with "Refused" is refused, with "No answer" gets none), 4 (in two projects; somebody else changes
it after its first read), 18 (a secret), 17 (may not be changed), 12 (Key Vault). In the open dialog `--action` takes
`set:<variable>=<value>` (`\n` for a line break, no comma), `rename:<variable>=<name>`, `remove:<variable>`, `undo:<variable>`,
`make-secret:<variable>`, `add:<name>=<value>`, `add-secret:<name>` (an invented value), `group-name:<text>`,
`group-description:<text>`, `review`, `back`, `look` (in the review: reads the group as Save does, so 4 shows somebody else's
change), `use-theirs` and `use-mine` (the first one not chosen). None of them saves.

## What is documented and assumed

- [Documented](https://learn.microsoft.com/rest/api/azure/devops/distributedtask/variablegroups/get-variable-groups?view=azure-devops-rest-7.1):
  the read, its scope `vso.variablegroups_read`, `$top`, `continuationToken`, the order, the fields, and that a secret comes with
  `"value": null`.
- Assumed: the next page's token comes in the `x-ms-continuationtoken` header, as elsewhere; `type` is `Vsts` or `AzureKeyVault`
  (any other is shown as the first); the project references may be left out of the list; the web address of a group
  (`LibraryActions.WebAddress`, for the browser and Copy link); that a
  token without the scope is answered 401; and that a person who may see no group gets an empty list, which leaves nothing out.
- [Documented](https://learn.microsoft.com/rest/api/azure/devops/distributedtask/variablegroups/update?view=azure-devops-rest-7.1):
  the save, `PUT _apis/distributedtask/variablegroups/{id}`, its scope `vso.variablegroups_manage`, its fields, and `actionFilter`.
- **Not known: whether the read of one group names its projects.** The field is documented, the sample has none. If it does not,
  Edit never opens but in the browser, and another read is needed.
- **Assumed: that Azure DevOps names every project of a shared group**, also one the person may not see. If it leaves one out, a save
  takes the group from that project; the app sees it only when the list named it or fewer than two are named.
- Assumed: that it takes the group as it was read, with fields it does not list; that `modifiedOn` changes with every save; that a run reads a group when
  it starts; that names are unique ignoring case; and what a secret sent as `null` becomes (above).
- Not found in Microsoft's text: that pipelines read names without regard to case. So a name changed in case alone has the same
  warning as any other new name.
- Nothing here has been tried against Azure DevOps.
