The Sprints page has three views: **Sprints** (Ctrl+1), **Backlog** (Ctrl+2) and **Plan** (Ctrl+3). To show them the token needs **Work Items** (Read); moving, ordering and changing need **Work Items** (Read & write). It also needs **Project and Team** (Read), as every connection does.

## Backlog

It lists the items of your team's requirement level that are in no sprint, in backlog order, then the current and coming sprints. The names of the levels, types and states are your team's, read from Azure DevOps.

- **Move to another place**: **S** moves the story to a sprint or the backlog. Its open tasks and bugs go along: then a dialog lists them first, and there is no Undo. Without any, it is sent at once, with Undo. Closed ones stay where they were done. It never changes state, assignee or order.
- **Reorder**: Alt+Up, Alt+Down, Alt+Home, Alt+End, or drag. This is [sent at once, with Undo](help:sent-at-once). It is off while a filter or **Mine** hides stories, since the app could not tell where the row would land.

## Other levels

Choose the level first in the filter row: features, epics or a level your team added. A higher level shows its items whatever sprint they are in, and has **Not placed yet** for items with no place in the order. Placing one for the first time asks first, because the app cannot take the place away again. Move to sprint and Plan work only on the requirement level.

## Plan

Two lists side by side: the backlog or a sprint on each. Tick with Space and move with S, or drag. Everything stays a **draft** on this computer until you send it, and is gone when the app closes (it asks first). **Review and send…** (Ctrl+Enter) reads the items again, shows every move and order change, and reads once more before sending: if anything differs, nothing is sent. There is **no Undo**.
