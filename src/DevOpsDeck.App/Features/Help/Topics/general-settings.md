What the settings on [Settings › General](place:settings-general) and [Settings › Pages](place:settings-pages) do. Everything there is saved at once, on this computer.

## Theme

**As the system** follows Windows or macOS between dark and light, also while the app runs.

## When I close the window

- **Exit** ends the app.
- **Keep in the tray** hides the window. DevOpsDeck's icon stays in the notification area (the taskbar's corner), notifications keep arriving, and a click on the icon brings the window back. Exit is in the icon's menu and in the palette (Ctrl+K). On a Mac the icon is in the menu bar, a click opens its menu, and no notifications are shown yet.

DevOpsDeck never starts with Windows by itself.

## When a pull request is completed

**Delete the source branch** and **Complete the linked work items** are what Set auto-complete asks for when a pull request has no completion options of its own. A pull request that has them keeps them. How it is merged is not a setting here: the pull request, a policy on its target branch or the [team profile](help:team-profile) says it, and else the dialog asks.

## Start on

The page you see when the app starts, chosen in [Settings › Pages](place:settings-pages). If that page is off or not there, the app starts on the first one that is.

## Pages and blocks

The order is the rail's and the palette's. A page that is off leaves both and reads nothing. Links still open its items beside, and notifications keep working. Settings is always on. A block of My work that is off is not shown and is not read for My work.

Some pages need a section of the [team profile](help:team-profile); their line says which. A page or block that Azure DevOps will not show you is left out too, and its line says so: **Show anyway** shows it all the same, and **Check again** asks once more.

**Show failed runs for**, on the pipeline runs block, sets how long a failed run stays on My work: 1, 3 or 7 days, or until you hide it (at most 30 days). It is 3 days unless you change it.

## Show technical details

Adds the exact request (method, address and content) to every confirm dialog.
