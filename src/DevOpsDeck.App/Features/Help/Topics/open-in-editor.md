## Link a folder

The first time you open a file, the app asks where your clone of the repository is. Type the folder, press **Choose...**,
or press **Search your folders...** and name a folder: the app looks in the folders you name for a copy of the repository that is
already on this computer, and links nothing without asking. The app checks that the folder is a clone of that repository. If its remote is another one, or its `.git` cannot be read,
you can still press **Link it anyway**.
You can change or remove links in [Settings › Folders and editor](place:settings-folders). Links stay on this computer: they are not part
of the team profile and are never sent to Azure DevOps.

## Open a file

- In a diff: **Open in editor** or **Shift+O**, at the line you are on.
- On the Files tab: the button on a file's row.
- On a comment about a file: its editor button.
- In the palette (Ctrl+K): "Pull request file: open in editor" and "Repository: open folder in editor".

## Which folder is used

If your clone or one of its worktrees is on the pull request's branch, that one is used. If not, the app opens your
linked folder and says which branch it is on. The app never runs git and never changes your branch.

Under a diff's header you see whether your file is the **same version as here**. If it differs, or your folder is on
another branch, the line numbers may not match.

## What opens files

Visual Studio Code, unless you choose another program in [Settings › Folders and editor](place:settings-folders). Put one argument on each
line. `{file}`, `{line}`, `{column}` and `{folder}` are filled in. Scripts and command shells cannot be chosen.
