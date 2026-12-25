On Windows, DevOpsDeck can show a notification when something needs you; on a Mac nothing is shown yet. It is off until you turn on **Notify me** in [Settings › Notifications](place:settings-notifications).

## When they arrive

Only while DevOpsDeck is running, also while its window is minimised. Closing the window exits the app; to keep getting notifications with the window closed, choose **Keep in the tray** under "When I close the window" in [Settings › General](place:settings-general). They then arrive until you choose Exit in the tray icon's menu or the palette (Ctrl+K).

The line under **Notify me** says when something keeps them away: you are not connected, you paused them for an hour in the tray, Windows has them turned off, or another DevOpsDeck window shows them.

The first check after you turn a kind on only notes what is there, so you are not told about old things.

## What each kind means

- **A pull request needs my review**: When a pull request enters Needs my review: I am a reviewer by name, have not voted, and it is not a draft. Once per pull request, and once more each time my vote on it is cleared (a new push that resets votes, or by hand).
- **Someone comments or votes on mine**: When someone else comments on, replies to or votes on a pull request I created. One notification per pull request per check.
- **My pipeline run fails**: When a run requested for me fails, as home's Failed group shows it: not cancelled, partly succeeded, rejected by an approver, or already fixed by a later run. A retried run that fails again notifies again.
- **A deploy waits for my approval**: When a deploy approval starts waiting for me (home's Waiting for my approval).
- **A work item is assigned to me**: When a work item in a sprint that home shows (one that is running, or still releasing by the release rhythm in the team profile) is newly assigned to me by someone else.

A failed run that you hid on My work, or one of a pull request that is closed, is not told.

When one check finds more than three of a kind, you get one notification for all of them.

## What a notification says

With several projects its title ends with the project's name. Work items are told only for projects that show Everything.

Notifications can show on the lock screen, and stay in the notification centre for a day. Titles can name customers or unreleased work. With **Show titles in notifications** off, a notification says "!4821 · billing-web" instead of the title. Comment text, branch names and addresses are never shown.

## Test, and take it away

- **Send a test notification** sends an invented pull request the way a real notification is sent.
- **Remove the registration…** (Windows) turns notifications off and removes what DevOpsDeck registered with Windows for them, for your user only. Do it before you delete the app; `DevOpsDeck.exe --unregister` does the same.
