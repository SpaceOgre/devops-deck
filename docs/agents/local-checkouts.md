# Local folders and opening files in an editor

Linking a repository to a clone on this computer, and opening a pull request's files there.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. Every `--action` name it mentions is also in the [arguments table](running-and-screenshots.md#fixture-mode-and-app-arguments).

## Rules that bind every change

- **Git is never run.** `.git` is read as files. The app never changes a branch or writes into a clone.
- **Nothing local goes anywhere**: no folder, path, branch of a clone or file content is sent to Azure DevOps.
- **Local file content is only hashed** ([`BlobId`](#paths-and-versions)): never shown, kept, logged or sent.
- **The log** holds the kind of result and the error type (`checkouts:` lines): never a folder, a file path, a branch or
  a repository name (`CheckoutServiceTests`, `OpenInEditorTests`).
- **Azure DevOps text never picks a program or its arguments.** A pull request's author controls its file paths: they
  pass [`RepoPath`](#paths-and-versions) before anything is read or opened.
- **The disk is read only when a diff, a file, the dialog or the tab is shown**, off the UI thread, with a 5 second
  limit and a one minute cache (`CheckoutService`). Never on a timer, never before the first frame.
- **Fixture mode and tests start nothing and read no real clone**: `ConsoleEditorLauncher` writes what it would do to
  stderr, and the files are `MemoryCheckoutFiles` built from `fixtures/default/checkouts.json`. `AppServices` without
  `Checkouts` given has no files at all.

## The parts

`Shared/Checkouts/` (plain classes; the two views aside, no Avalonia):

| Class | What it does |
|---|---|
| `LocalCheckoutSettings` | The settings group `localCheckouts`: links keyed by (organisation `ActiveConnection.CacheKey`, repository id), each an ordered list of folders and which of them were linked by hand; the search folders; the editor choice. Personal: never in a profile or its export. |
| `ICheckoutFiles` | The disk (`DiskCheckoutFiles`, links read by `ReparsePoint`), or invented files in memory. |
| `GitRemote` | An Azure DevOps remote URL reduced to organisation, project and repository. |
| `GitFolder` | A clone read from `.git`: folder or `gitdir:` file, `commondir`, remotes, `HEAD`, loose or packed refs, worktrees. |
| `CloneFinder` | "Search your folders". |
| `LocalPaths` | [What someone else wrote](#what-someone-else-wrote): network paths, links, hidden characters. |
| `RepoPath`, `BlobId` | [Paths and versions](#paths-and-versions). |
| `CheckoutService` | Links, checking a folder, choosing a folder for a pull request, comparing a file. |
| `CheckoutText` | The line under a diff's header and why a folder cannot be used. |
| `IEditorLauncher`, `VsCodeLink`, `EditorProgram` | [Opening](#opening). |
| `LocalCheckouts`, `LinkPrompt`, `LinkFolderViewModel`, `LinkFolderOverlay` | What the window and the slices use; the dialog. |

## Remotes

Accepted: `https://dev.azure.com/{org}/{project}/_git/{repo}` (with or without a user name), the same without a project
(a repository named like its project), `https://{org}.visualstudio.com/[DefaultCollection/]{project}/_git/{repo}`,
`git@ssh.dev.azure.com:v3/{org}/{project}/{repo}` (also as `ssh://`), and `vs-ssh.visualstudio.com`. Names ignore case
and are unescaped; a trailing `.git` or `/` is dropped. Only those hosts exactly: a look-alike gives no match. Nothing is
read from Azure DevOps for it: the triple comes from the connection, the pull request's repository name and its web
address. `include`, `insteadOf` and SSH host aliases are not followed: such a clone needs "Link it anyway".

## Which folder

Among the linked folders and their worktrees (`<common dir>/worktrees/*/gitdir` and `HEAD`; one whose folder is gone is
left out), the first on the pull request's source branch (none when the branch is in a fork, `forkSource`: a local
branch of that name is another one); else the first linked folder that can be used. A folder whose
remote is another repository is not used unless it was linked by hand. No scan of the disk is involved.

## What someone else wrote

A downloaded or extracted folder, and the pull request itself, can hold paths that name another server. Asking Windows
about such a path (even `Exists`) connects to it and may offer the user's credentials. So every path read from inside
`.git` (`gitdir:`, `commondir`, `worktrees/*/gitdir`) is refused when it is a UNC, device or `\??\` path, unless the
linked folder is on that same share (`LocalPaths.TryFromGit`): the clone reads as unreadable, a worktree is skipped.
Links, in `.git` or in the working tree, are followed one hop at a time by their text (`LocalPaths.Follow`), refused at
the first hop that is not allowed, before anything asks about what it names, and after 40 hops. `ICheckoutFiles.LinkTarget`
therefore never resolves; "Search your folders" only asks whether a folder is a link. `HEAD` is read up to 4 KB, its first line;
a branch name with control or direction characters is unknown; at most 100 remotes are kept.

A folder that does not answer within 5 s is "too slow" for a minute and is not asked again in that time; everyone asking
while a read runs shares it, so a dead drive holds one thread. The dialog checks what is typed once the box rests 300 ms.

**No path is made full by asking the disk.** On Windows `Path.GetFullPath` walks the real path, through any link, as
soon as the text holds `~`, so nothing in `Shared/Checkouts` calls it or `Path.GetRelativePath`: `LocalPaths.Full`
resolves `.` and `..` by text. Only `DiskCheckoutFiles` uses `File` and `Directory` (its methods make paths full
themselves, so they are asked only about checked paths). `PathSafetyTests` reads the sources for both rules.

A link is read from its reparse point, with its "relative" mark: `FileInfo.LinkTarget` drops the `\??\` prefix, which
would make `\??\Volume{...}` or a lower-case `unc` look like a name inside the folder. An absolute target that is not a
drive or UNC path keeps the prefix and is refused. With the linked folder on a share, only that share is ever asked.
A worktree entry counts only when that folder's own `.git` file names the entry back, both compared with their links
resolved, so a clone linked through a junction keeps its worktrees. A `subst` drive is no link: a clone linked through
one does not show the worktrees Git recorded under the real drive (link the real folder).

On Windows a name ending in a dot or a space is refused in a path from `.git` and in a link's target: Windows drops them
when it opens a name, except behind the `\\?\` prefix a long path needs, so the check and the open could see two files.
Off Windows a link target with `..` after a name is refused, since the OS follows the name's link before going up.

## Paths and versions

`RepoPath.TryResolve` takes a path as Azure DevOps writes it (`/src/a.cs`) and refuses: anything not starting with one
`/`; empty, `.` and `..` segments; a segment ending in a dot or space or starting with `-`; `\`, `:`, control, format
(direction marks, zero-width) and line separator characters; Windows device names (also with an extension); a result
outside the folder; and a path through a link or junction with a hop that leaves the folder or names a refused segment.

`BlobId.Matches` computes git's blob id (SHA-1) of the local bytes, as they are and with CRLF made LF, and compares it
with the change's object id: "Same version as here", "differs", or "not in your folder". Other clean filters (LFS, an
`eol` attribute) can make the same file read as differing. A file over 20 MiB is not compared (`CheckoutService.MaxFileBytes`).

## Opening

- **VS Code** (default): `vscode://file/{path}:{line}:{column}`, every path segment percent-escaped, the drive's colon
  kept. A file always gets a position (line 1 without one): without it VS Code opens a `.code-workspace` as a workspace,
  with its settings and tasks, instead of as text. `VsCodeLink.IsOurs` is its own check (scheme `vscode`, host `file`, no user, port, query or fragment, unchanged
  by being parsed). `IUrlLauncher`'s checks on web addresses are untouched. Whether the scheme has a handler is read once
  (`VsCodeScheme`, `AssocQueryStringW`; nothing is written to the registry).
- **Another program**: a full path the user picked with a file picker, `UseShellExecute = false`, one `ArgumentList`
  item per line of the arguments, `{file}`, `{line}`, `{column}`, `{folder}` replaced in one pass. Refused: script files
  (on Windows anything but `.exe`), and programs that run what they are given: shells, script hosts and runtimes
  (`cmd`, `powershell`, `wsl`, `python`, `node`, ...), `explorer`, `msiexec`, `regsvr32`, `wt`, `conhost`. A folder is passed alone. Never filled from a profile, a
  link or Azure DevOps.
- The OS's default program for a file is never offered.

A `.code-workspace` file is not given to another program: which are built on VS Code cannot be told, and they would open
it as a workspace. A file that differs from the version shown is said to in the notice.

## Where it shows

- **Diff header**: "Open in editor" (`EditorButton`) and, for a linked repository, the line under it (`LocalLine`):
  folder, branch and "Same version as here" (success colour), or a warning (another branch, "Line N may not match", a
  folder that is gone). Without a link there is no line.
- **Shift+O** (pull request keys): the diff's line (a removed line: the nearest new line), the Files tab cursor's file, or
  the selected thread's; the footer names it while a diff is open. **A Files tab row** and **a thread on a file** have a
  button (the row's only in the full-width tree: beside a diff the names keep the room).
- **Palette**: "Pull request file: open in editor", "Repository: open folder in editor", "Repository: link a folder".
- **The "Link a folder" dialog** opens the first time a file is opened in an unlinked repository, or when the linked
  folder cannot be used: type, Choose or Search your folders; the folder is checked as it changes; "Link and open" links it and
  goes on. Another repository's clone warns and offers "Link it anyway". While it is open the palette and F5 do nothing.
- **Settings › Folders and editor**: the repositories of every connected project (`ProjectRepositories`, at most one request a
  project, side by side, only while the page is shown; a project that was read is not read again) with folder and state, Change /
  Link, Remove, Search your folders with a check box per match, and what opens files. With several projects each has a heading,
  in the app's order, and a repository in a button's name or a found clone says its project. A project that fails or is refused
  says so under its own heading and is asked again when the page is shown again. A link is to a repository's id, which is of one
  project, so two of one name never share one; a link whose repository is in no list stays in the file (`LocalFoldersTests`).

Search your folders looks only when pressed and only under folders the user names: at most 3 levels deep, stopping at a folder
with `.git`, skipping `node_modules`, `bin`, `obj`, hidden folders and links, at most 5,000 folders (waiting ones counted), cancellable; Cancel returns at once, also while a drive hangs, and a search gives up
after a minute.

## Linking again

Settings' "Change..." replaces the folder it was pressed for. "Repository: link a folder" (which starts empty) and the
dialog an open brings up add a folder, put first. The other linked folders stay, and ticked clones are added after them,
also by "Link it anyway". "Link it anyway" marks only that folder. Folders are compared with either
slash, without a trailing one, and without case on Windows (`LocalPaths.SameFolder`).

## When the line is read, and what a commit's diff says

The line under a diff's header is read when a file is shown, and again after F5, when the window gets the focus back
(`LocalCheckouts.Refocus`: a branch is usually switched in another program), when a link changes, when the source branch
of the shown pull request moves, and by the fresh read of an open. In a commit's diff it compares with that commit's
version; a file the pull request renamed later is looked for under its new name. A thread of another iteration that
Azure DevOps did not track opens at its anchor with "The line may have moved". A second open of a file while one is
starting is ignored. "Another program" is saved as the choice only once one is picked, and its arguments when the box is
left.

## `--action` and fixtures

Fixture mode reads `checkouts.json` and its files when first asked, not at start-up (`CheckoutService.Seed`,
`DeferredCheckoutFiles`).

On a pull request pane: `open-in-editor`, `open-folder-in-editor`, `link-folder`. With the dialog open:
`link-folder:<path>`, `link-find-clones`, `link-tick:<n>`.
`open-in-editor` and `open-folder-in-editor` start a program, so an `--action` runs them only in fixture mode, and
`palette-enter` too, since it can run any palette row (`AppArguments.RefusedAction`, also in `--timing-probe`). On Settings: `tab:localfolders`, `local-find-clones`,
`local-tick:<n>`, `local-editor:vscode|program`.

`fixtures/default/checkouts.json` describes the invented clones (`{root}` is `D:` on Windows, `/Users/alex` elsewhere):
orders-api linked, on `main`, with a worktree on !4821's source branch; search-indexer linked to a folder that does not
exist; billing-web cloned and not linked. File contents come from the fixtures' blobs.

What must change together: `checkouts.json`, the blob ids in `changes-4821*.json` (the "same version" state rests on
them) and `OpenInEditorTests`.

Unverified: `vscode://file` has not been tried against a real VS Code, so how it reads the escapes (spaces, `#`, `%`,
non-ASCII), UNC paths and the line and column is as documented. Nor has another
program been started, or a real clone, worktree or network drive read by the app.
