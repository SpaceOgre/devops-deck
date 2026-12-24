What DevOpsDeck keeps on this computer. [Settings › About](place:settings-about) shows the folders.

| What | Where |
|---|---|
| Your token | the system's secret store |
| Settings, the connection, the applied team profile and the wiki you chose | `settings.json` in the data folder |
| Stored lists (of a wiki its name and branches, never its pages), profile pictures, what the last check of the token said, files marked as viewed, what was notified | `snapshots.db` in the data folder |
| Draft comments on pull requests, until you publish or discard them | `drafts` in the data folder |
| Files written for "Send to Claude", for 24 hours | `handoff` in the data folder |
| The log | the log folder |

The log keeps failed requests, refreshes and actions by name and status: never the token, a request or response body, a query string or comment text.

## Clear stored lists

In [Settings › Connection](place:settings-connection). The stored lists, the profile pictures, what the app has seen the token do and the files written for "Send to Claude" are deleted, and everything is read again. The pipeline runs you hid on My work show again. The token, the connection, your settings and your draft comments stay.

## Change the project

**Change…** in [Settings › Connection](place:settings-connection) asks for the project, its team and what happens to the team profile. A profile is made for one project, so another project removes it unless you choose **Keep it**. You can export it first. Another team in the same project keeps it.

## Disconnect

Removes the token, the saved organisation, project and team with the team profile, which wiki you chose, and everything that was read. Changes to the profile that you have not applied go too, and so do your draft comments: this computer has the only copy, and the dialog says how many there are. The dialog offers to export the profile first. Nothing changes in Azure DevOps: revoke the token there if you no longer need it.
