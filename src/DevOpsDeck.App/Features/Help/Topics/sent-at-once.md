Most actions open a dialog that says what will happen in Azure DevOps, and wait for you to confirm. To see the exact request (method, address and content) in every such dialog, turn on **Show technical details** in [Settings › General](place:settings-general), or use the palette. A few small ones, each undone in one step by you, are **sent at once**: the notice at the bottom of the window says what was done and has **Undo**.

## Which actions

| Action | Key | Undo |
|---|---|---|
| Like a comment, remove your like | the thumb | removes or gives the like again |
| React to a work item's comment, take your reaction back | a chip under the comment, or the face at its author line | takes it back or gives it again |
| Resolve a thread | E | sets the status it had (active or pending) |
| Reactivate a thread | Shift+E | sets the resolved status it had (resolved, won't fix, closed or by design) |
| Assign a work item to me | M | gives it back to whoever had it, or leaves it unassigned |
| Move a work item to a state | T, the **Next:** button and the state button's menu | moves it back to the state it had |
| Move a story to a sprint or the backlog, when no open task or bug goes with it | S, "Move to sprint…" | moves it back to where it was |
| Move an item up or down a level of the backlog or a sprint (Sprints page, Backlog tab) | Alt+Up, Alt+Down, Alt+Home, Alt+End, or drag | puts it back between the items it was between |
| Make priority, Remove priority (Merge queue page) | none | removes or adds the priority label again |
| Flag a pull request you review, remove your flag | G, Shift+G | removes or sets your flag again |
| Add a tag that exists, remove a tag (pull request, work item) | Shift+T, the × on a tag | removes or adds that tag again |

Flag on a pull request you do not review asks first: it adds you as an optional reviewer, with no vote and the flag set. Remove flag later clears only the flag; you stay a reviewer. Flag never changes your vote, and a reviewer who declined stays declined.

A move to a completed or removed state (Closed, Done, Removed), or to a state whose kind the app does not know, still asks first. So does moving a story whose open tasks and bugs go with it: the dialog lists each one, says how many closed ones stay, and has no Undo (move the story again to take it back). Every other action asks first too: deploys, approvals, runs, votes, auto-complete, drafts, replies and new comments.

Giving a place to an item listed under "Not placed yet" asks first too, because the app cannot take the place away again. After that it moves like any other.

A tag that does not exist yet asks first: everyone in the project will see it. Several tags ticked in one list are each sent with their own Undo when you close the list with Esc, a click outside it, "+ Tag" or Create. If the list closes any other way (you switch page or window, open the command palette, or the pull request is completed), nothing is sent. If something could not be sent, the notice names it.

E and Shift+E act on the thread you see: from another tab they first show the Comments tab with the selected thread, and the next press resolves or reactivates it. In the command palette the entry names the thread. Holding a key acts once.

## Undo

- **Undo** is on the notice, and first in the command palette (Ctrl+K) as "Undo: …", so the keyboard reaches it.
- It lasts until the notice is closed, the next action's notice replaces it, or you switch connection or profile.
- Undo is itself an action sent at once, and its notice offers Undo again.
- While a dialog is open or something is being sent, nothing else is sent: the notice says "Finish the open action first", and Undo stays offered.

## What Undo cannot take back

Undo sends the opposite request. What Azure DevOps did by itself in between stays:

- notifications it already sent (to an earlier assignee, a comment's author, followers);
- history entries and revisions;
- on a state change, the fields the process sets: the reason, the activated, resolved or closed dates, the board column;
- on a move to a sprint, the story's place in the sprint's order and on its board;
- on a thread, the line Azure DevOps adds when a status changes;
- in the merge queue, what the queue did with the label in between;
- on a flag, a notification, if Azure DevOps sends one (not documented);
- on a move up or down, a history entry. If the two items it was between are gone or have moved, Undo is not sent and the notice says so.

## When it is not possible

- If someone changed the work item since, or the process does not allow the move back, Azure DevOps refuses Undo: the notice says so, and nothing changes.
- A thread has no revision Azure DevOps could check. If the app has read since that someone changed the thread, Undo is not sent and the notice says so; a change made after the last read is not seen, and Undo sets the earlier status over it.
- Make priority leaves a priority label someone else added in the meantime alone, and offers no Undo for it.
- If you became a reviewer after the list was read, Flag's dialog (which adds you) sends nothing and says so: press Flag again, and it is sent at once like any flag. If you are no longer a reviewer, Flag says so and reads the list again.
- If Azure DevOps's answer does not say what Undo needs (a work item's new revision, the thread status it set, or the flag it set), the notice says so and offers no Undo.
- If the app does not know the way back, the action asks first instead, and says why: a work item whose assignee's sign-in name is not known yet (refresh the list), a state the type does not list, a thread whose status Azure DevOps did not say.
