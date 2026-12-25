The **Library** tab of the Pipelines page lists the project's variable groups. The filter finds a group by its name, or by a variable's name or value. It needs **Variable Groups** (Read) on the token; without it there is no tab.

## Secrets and what is kept

A secret's value is dropped as soon as it is read, so it cannot be shown, found or copied. Every variable of a Key Vault group counts as secret. Nothing of a group is stored on this computer.

In a group's pane, **Enter** or **Ctrl+C** copies the value under the cursor; in the list, Ctrl+C copies the group's name.

## Changing a group

**Edit…** (Shift+E) needs **Variable Groups** (Read, create & manage) and your own right to manage the group.

- A group that holds a secret is edited in the browser. Azure DevOps does not say that a secret sent back unread keeps its value, and a wrong guess would empty every secret in the group.
- So are a Key Vault group and a group the app does not fully understand, such as one whose answer does not name every project that uses it. The app says why.
- A save replaces the whole group, for every project that has it. The review names those projects and every change, and there is no Undo.
- The group is read again right before the save. If it changed, nothing is sent and you see the changes. A change made in the instant between that read and the save is overwritten, as Azure DevOps cannot refuse it.
