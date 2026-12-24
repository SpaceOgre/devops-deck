# Backlog levels

The Backlog view of the Sprints page shows one level of the team's backlog at a time: the requirement level (stories, with
its sprints: [Backlog view](work-items-sprints.md#backlog-view)) or a **portfolio level** above it: features, epics, or a
level of the team's own, such as ideas. This guide is about what the levels add; what is not said here is as on the
requirement level.

## Where the levels come from

`TeamBacklog.Levels` (`BacklogLevel`: id, name, types, default type), read with the team's other backlog settings
([one answer for several lists](platform.md#sync)): the configuration's `portfolioBacklogs` by `rank`, highest
first, then `requirementBacklog`. The task level is no choice. A level the configuration marks `isHidden` or lists in
`hiddenBacklogs` is no choice either, but its types are still the parents of the level below. The requirement level is
always a choice, also when hidden: Sprints and Plan are about it. No level, type or state name
is in the code.

**`TeamBacklog.At(levelId)`** is the same settings as that level sees them: its types, default type and the types of the
level above take the requirement level's place. So the WIQL, the finished states, "can its order be changed", "what is a
new item" and "what can be its parent" are the same functions on every level. Such a view is never remembered as the
team's settings (`BacklogLists.Apply`). `null` for a level that is gone, hidden, or the requirement level itself.

**What is finished** is decided state by state (`TeamBacklog.ClosedStates`): the configuration's mapping, and for a state it
does not map, the type's own category. Microsoft's own sample maps a type and leaves its Removed state out, and such an
item is not open. So the states of every type of the level are read, through the states cache.

**What is a story** (an item that heads those under it, on the Sprints view, home and a version's contents) is
`TeamBacklog.IsStory`: the types of the team's requirement level. `WorkItemRules.StoryTypes`, the standard processes'
types, answers only until the team's settings are known on the connection. The icon of a type
(`WorkItemRules.IconKey`) goes by its name and is decoration: an unknown type has the neutral icon. The icon id of the
type's definition is not used, since the states cache does not keep it.

## Choosing a level

`BacklogLevels` (the page's `Levels`) owns one `BacklogBoard` per level shown so far; `SprintsViewModel.Backlog` is the
shown one's. So the selection, a move still waiting, its Undo and a started new item belong to their level, and the view
only follows `Backlog`. Leaving a level gives its lease back and sends its waiting move; what closes the page or the app
asks every board (`HasUnsentMove`, `FlushMovesAsync`).

- The chooser is first in the filter row, with each level's default type's icon and colour; hidden for a team with one level. It is drawn in the
  window's overlay, so a screenshot shows it open.
- Palette: "Backlog: show Epics", from any view of the page. `--action level:<name>`, `levels` (the chooser, open),
  `show-finished` (the tick).
- Remembered per team in `settings.json` as `sprints.levels` (`ChosenBacklogLevel`: organisation, project and team id, and
  the level's id, never its name); the requirement level has no entry. A level the team no longer has or shows gives way to the
  requirement level, and its entry goes.
- The New button is beside the filter from `Size.ListPane` up, else in the line below (`BacklogLevels.IsWide`).

## What a portfolio level shows

`BacklogRules.Group` for a list with a `Level`:

- One group named as the level, "5 open": its items under the backlog iteration, **whatever iteration they are in**, in
  the order field's order, then id. No sprint groups, children, Plan button or count line.
- **Not placed yet**, "2, newest last": the items without a value of the order field, by id; only when there are any.
- With the tick on, the completed and removed ones, changed last first, in a group named by the level's own states
  ("Approved and rejected", `BacklogRules.FinishedWords`). The tick's text uses the same words.
- A row says its parent on line 2, "in Billing revamp" (`BacklogRules.ParentNote`), on whichever level the parent is:
  **nothing assumes that a parent is on a higher level.** A parent that could not be read is its id.

## Requests

`LoadBacklog.RunLevelAsync`, one source per level (`SourceKey` with the level's id), read only while that level is shown
and polled as the requirement level:

| When | Requests |
|---|---|
| A refresh | 1 WIQL ($top 401) and 1 batch per 200 items; 1 batch for parents not in the list, when there are any |
| With the tick on | 1 WIQL more ($top 201) and 1 batch, and 1 for their parents |
| A type of the level, or of a listed parent, not read that day | 2 (its definition and states), also when no item of it is listed; none per poll |
| A move or Undo when the list is not shown, or was read longer ago than a poll | 1 WIQL and its batches (as a refresh, no children) |
| The team's settings | none: shared with the other lists for an hour |
| Opening the chooser | 2 per level whose default type was not read that day, once |

At most `MaxStories` (400) open and `MaxFinished` (200) finished items; past the first cap the "Showing the first N" line shows and the
order cannot be changed, as on the requirement level. The finished ones have a WIQL of their own so they never push an open one out; it is read last, and an item in both is finished.

## Create

The [New user story](work-items-sprints.md#new-user-story) form and check, on `At(level)` of settings read anew. The title names the level's
default type ("New idea"). Left out: Where (only the requirement level goes into sprints), Parent on the top level, and
Description or Acceptance criteria when the type's fields do not have them. Parents are the open items of the level
right above. It is placed against the first or last item that has a place. A level removed since says so.

## Rearrange

As [Rearranging the backlog](work-items-sprints.md#rearranging-the-backlog), with the same request and the same one place for `parentId`
(`BacklogMoveSend`: the item's own parent as read just before, 0 without one), also when that parent is on a lower level.

- An item not placed yet counts as after the last place (`StoryOrder.IsUnplaced`): Alt+Up or Alt+End puts it last,
  Alt+Home first, a drop between two that have a place; Alt+Down says why not. Only items with a place are named as neighbours.
- **That first place is confirmed** (`ReorderBacklogStory.Placement`), a key's as a drop's, at once: "no place" cannot be sent
  back, so it is not a direct action. The dialog says where it goes and that the app cannot take the place away; the toast
  has no Undo. The row stands where it would go meanwhile and goes back on Cancel. Until it is confirmed there is nothing
  to send when the app closes. From then on the item moves directly, with Undo, as any other.
- While the placement waits for another send, a further key or drop on the item makes it anew, after the moves made since
  (which are reworked without it): still one question, one request. Once the dialog is open nothing moves the item behind it (`OrderReasons.AskedReason`). A placement that is
  cancelled, refused or dropped takes the item's later moves with it. No direct move is ever sent for an item without a
  place in the list last read, unless its placement was accepted; nor a placement for one somebody has placed meanwhile.
- When the read after it still shows no value, the notice says that Azure DevOps gave none (`StillUnplaced`). In fixture
  mode it always does: the fixtures never change.
- **A move that was not made** (`OrderQueue.TakeBack`: cancelled, refused, not answered) is taken out of the moves made after
  it, and the later moves of the same item go with it; an earlier one never does. Each keeps the order it was made in
  (`OrderChange.Before`, `After`) and is made again on the order without that move: first or last if it was, else beside the
  nearest item it passed. One that then changes nothing goes too. Only our own changes are reworked so, never from a list
  read since, so the check below still finds a colleague's. After a send that failed the next one reads the list first.
- **No Undo while a move waits** (`OrderQueue.Waiting`), of any item: it says which one is not done yet. Asked at the press and
  again as it is sent. So an Undo is made on top of what is there, and a move made while it is sent is built on it, as on any
  other. `OrderQueueTests` walks every short sequence of moves, Undos and answers: a new rule of the queue goes in its model too.
- **The first reason stays**: the notice of a move sent or refused right after a failure keeps that failure as its first
  line (`ActionPipeline.KeepFailure`), also while the next question is open.
- **Undo after another level or view was shown** reads that level's list first; a changed order, or a list that cannot be
  read, sends nothing and says so.
- **Where the item itself stands** is checked for every move and Undo (`BacklogMoveSend.WhyNot`): with our accepted moves
  counted, it must stand between the neighbours the change starts from, else a colleague's later move of it would be
  overwritten. An item beside it that moved, closed or came in between refuses it too: the notice says either. Standing
  already where it is sent to is no reason to refuse (nothing changes; fixture mode always reads so after a move).
- A finished item is not moved, and says so. A refusal puts the item back, as everywhere.

**Move to sprint and the Plan** are the requirement level's: on another level the button is off with its reason.

## Documented and assumed

- Documented: Backlog Configuration's `portfolioBacklogs` with `rank`, `isHidden` and `defaultWorkItemType`, and
  `hiddenBacklogs`.
- Assumed: a hidden level is in one of those two (the team settings' `backlogVisibilities` is not read).
- Assumed: Reorder Backlog Work Items takes a portfolio item too (its page does not limit it to one level), and the
  item's own parent as `parentId` also when that parent is on a **lower** level (an idea under a feature). A refusal puts
  the item back.
- Assumed: an item without a value of the order field gets one when it is placed, also with `previousId` and `nextId` both 0
  when nothing on the level has a place.
- Not yet tried against Azure DevOps.

What must change together: `BacklogLevelsTests`, `BacklogLevelsWindowTests`, the stops in `OtherTeamTour`, and the levels
in `tools/fixtures/make_backlog.py` (Ideas, Epics, Features; idea 4321's parent is the Feature 4090, on a lower level) and
`make_other_team.py` (Initiatives, Themes; 6005's parent is a Compliance check).
