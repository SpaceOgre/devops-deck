# Notification checks

## `check.ps1`: what a script can see

```powershell
dotnet publish src/DevOpsDeck.App -c Release -r win-x64 -o publish/win-x64
pwsh -NoProfile -ExecutionPolicy Bypass -File tools/notifications/check.ps1 -Exe publish/win-x64/DevOpsDeck.exe
```

Run it in a real terminal. An agent's sandboxed shell may write HKCU into a private copy that Windows' notification
platform does not read: `Setting` then reads `0x80070490` and COM cannot start the activator.

It uses its own identity (`DevOpsDeck.NotificationCheck`, CLSID `{A4E81B62-5F07-4C3E-B9D1-7E26C0F84A15}`), never the
app's, sends silent toasts (straight to the notification centre: no popup, no sound) and removes every key and history
entry at the end. It prints the keys before and after each step and ends with "Nothing is left." or the keys left.

## Manual checklist: what only a person can see

Confirmed on Windows 11: items 1 and 2 (a test notification with the app's name, icon and
Open button), and in the tray checklist below the icon and its menu (items 1 and 4, with Pause greyed while "Notify me"
is off). Nothing else here has been checked by a person yet.

Use the app's own registration (Settings › Notifications), with `--fixtures fixtures/default` off, so on a real
connection, or check the look with **Send a test notification**:

1. **The popup**: Send a test notification shows a toast at the bottom right with the title line, the body line and one
   **Open** button; nothing else (no image, no reply box).
2. **Name and icon**: the toast's header and Windows Settings › System › Notifications list "DevOpsDeck" with the app
   icon (a dark "D" in three layers on soft cyan), not a blank square or the exe's name.
3. **Ids only**: with "Ids only" chosen, the toast says "Review requested" / "!1234 · sample-repository": no title.
4. **A real click**: with the window minimised, click a real notification (or its Open button): the window comes back
   to the front and the item opens beside the page. Close the app, click a notification in the notification centre: the
   app starts and opens the item once home has loaded.
5. **Replacement**: two events about the same item leave one toast in the notification centre.
6. **Do not disturb**: with Do not disturb on, no popup shows, and the toast is in the notification centre.
7. **Turned off in Windows**: turn DevOpsDeck off in Windows Settings › Notifications, show the Notifications page
   again: the status line says Windows has them off and where to turn them on.
8. **Remove the registration**: the dialog names the keys; after it, "Notify me" is off, the notification centre has
   none of the app's toasts, and DevOpsDeck is gone from Windows Settings › Notifications (it may need the Settings app
   reopened). `DevOpsDeck.exe --unregister | Out-Host` in PowerShell (the pipe makes it wait for the GUI exe) prints the same and "Nothing was registered." a second time.

## `check-instance.ps1`: the single instance

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File tools/notifications/check-instance.ps1 -Exe publish/win-x64/DevOpsDeck.exe
```

It uses its own identity (`DevOpsDeck.InstanceCheck`: its own named mutex and pipe), never the app's, so a running
DevOpsDeck is neither reached nor reaching it. It starts the exe's hidden `--instance-check serve`, checks that a second
claim is refused, that "show" and a click's arguments arrive intact and that a message the app does not accept is
refused, then that the identity is free once the first process has exited. Nothing outlives the processes (it deletes its
temporary output file).

## Manual checklist: tray and background

On a real connection (not fixture mode, which prints what the tray would show instead of showing it):

1. **Choosing the tray**: Settings › General › When I close the window › Keep running in the tray: an in-app toast says
   where the app goes, and the DevOpsDeck icon (a dark "D" in three layers on soft cyan) appears in the notification area at once (it may
   sit in the overflow, behind the ^). Its tooltip says "DevOpsDeck".
2. **Closing to the tray**: the close button (or Alt+F4) hides the window; the taskbar button goes, the icon stays. The
   first time, with notifications on, a notification says "DevOpsDeck is still running"; never again after that.
3. **Coming back**: a left click on the icon, and its menu's Open DevOpsDeck, show the window in front with the page as
   it was.
4. **The menu**: a right click shows Open DevOpsDeck, Pause notifications for 1 hour (greyed while notifications are off),
   a line, Exit.
5. **Pause**: Pause notifications for 1 hour; the menu then says "Paused until HH:MM · Resume" and the tooltip names the
   time; the Notifications page's status line says it is paused. A review requested meanwhile shows no notification, and
   none for it after the pause ends. Resume (or waiting an hour) gives Pause back.
6. **A notification while hidden**: with the window in the tray, a new review request (or a failed run of mine) shows a
   notification within about 5 minutes (10 on battery saver); clicking it brings the window back and opens the item.
7. **Exit**: the menu's Exit and the palette's Exit (Ctrl+K, Exit) quit even with the tray chosen; the icon goes at once
   (no ghost icon left until the pointer passes over it). Back to Exit in Settings: the close button quits again and the
   icon goes.
8. **A second start**: with DevOpsDeck running (window shown, minimised or in the tray), start `DevOpsDeck.exe` again: no
   second window; the first one comes to the front. Clicking a notification shown before "Notify me" was turned off
   (so the first instance does not hold the click activator) opens its item in the first window, too.
9. **Fixture mode is apart**: `DevOpsDeck.exe --fixtures fixtures/default` started while DevOpsDeck runs opens its own
   window, and the running one is untouched.
