What DevOpsDeck keeps on this computer. [Settings › About](place:settings-about) shows the folders.

| What | Where |
|---|---|
| Your token | the system's secret store |
| Settings, the connection, the applied team profile and the wiki you chose | `settings.json` in the data folder |
| Stored lists (of a wiki its name and branches, never its pages; the Library's variables never), profile pictures, what the last check of the token said, files marked as viewed, what was notified | `snapshots.db` in the data folder |
| Draft comments on pull requests, until you publish or discard them | `drafts` in the data folder |
| Wiki pages you wrote and did not save, with their pictures, until you save or discard them | `drafts` in the data folder |
| Files written for "Send to Claude", for 24 hours | `handoff` in the data folder |
| `settings.json.before-update`, a copy of your settings while a new version starts for the first time | the data folder |
| A new version of the app you downloaded | `%LOCALAPPDATA%\DevOpsDeck\updates` on Windows |
| The version before, until the new one has shown that it works | beside the app |
| With notifications on (Windows): their registration and icon | the registry (your user) and the data folder |
| The log | the log folder |

The log keeps failed requests, refreshes and actions by name and status: never the token, a request or response body, a query string or comment text.

## New versions

A downloaded app asks GitHub once a day whether there is a new version. The request says nothing about you or your work, and your token is not sent. Turn it off in [Settings › About](place:settings-about). An app you built yourself never asks.

On Windows, **Restart and update** installs it: the app closes, the new version takes its place, and it opens again. Nothing is installed until you press it. If the new version fails, the one before comes back with your settings as they were; if they cannot be put back, Settings › About says so. Your drafts and everything else stay as they are either way.

## Clear stored lists

In [Settings › Connection](place:settings-connection). The stored lists, the profile pictures, your marks for viewed files, what was notified, what the app has seen the token do and the files written for "Send to Claude" are deleted, and everything is read again. The pipeline runs you hid on My work show again. The token, the connection, your settings, your draft comments and the wiki pages you have not saved stay.

## Several projects

**Add a project…** in [Settings › Connection](place:settings-connection) adds one of the same organisation, up to four in all. My work and the notifications cover all of them. The row at the top of a page chooses the project it shows (Alt+2 to Alt+5); Pull requests and Pipelines can show all together too (Alt+1). **What needs me** shows only your reviews, pull requests, failed runs and approvals there. **Remove from this app…**, in the project's menu, deletes what is stored of that project on this computer; your draft comments and the wiki pages you have not saved stay.

## Change the project

**Change the project or team…**, in the menu of the first project in [Settings › Connection](place:settings-connection), asks for the project, its team and what happens to the team profile. A profile is made for one project, so another project removes it unless you choose **Keep it**. You can export it first. Another team in the same project keeps it.

## Disconnect

Removes the token, the saved organisation, project and team with the team profile, which wiki you chose, and everything that was read. Changes to the profile that you have not applied go too, and so do your draft comments and the wiki pages you have not saved: this computer has the only copy, and the dialog says how many there are. The dialog offers to export the profile first. Nothing changes in Azure DevOps: revoke the token there if you no longer need it.
