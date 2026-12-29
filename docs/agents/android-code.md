# Code and files on the phone

The repositories, their folders and files, and how a file, a pull request's file and a log are shown
(`src/DevOpsDeck.Phone/`, `CodeViews`, `FileView`, `CodeBar`). Nothing here writes, but a comment on a line
([What the phone may send](android-writing.md)).

## The place and its files

- **`RepositoriesPage`**: "Opened recently" (at most 5, only without a filter), then all by name. A disabled repository is left
  out. One without a default branch is empty, and says so without a request.
- **`FolderPage`**: folders before files, and the folder's README under them, through `MarkdownView` with
  [its rules](markdown.md#markdown). `CodePaths` turns its relative links into the web's addresses, which `PhoneSession.ScreenFor`
  opens here when they name this project's repository and a branch. A commit, a tag, another project, a repository that is not
  known, and what leads out of the repository are never guessed. A README over 256 KB is not shown under the folder.
- **A branch chosen** (`BranchSheet`, `Navigation.Switch`) moves the folders under it on the stack as well, so back stays on it. A path
  that is not on the branch says so and keeps the button. The shown branch is second in the chooser, after the default one.
- **`CodeFilePage`** gives the same rows as a pull request's file (`FileRows`), without changes. A file that is binary, larger than 1 MB, empty or
  not on the branch says so.
- **The search icon** in a folder's header searches that repository ([Search](android.md#sprints-work-items-and-search)); in an open
  file it finds in that file.
- **A file's page has one bar of tools** (`CodeBar`; a log's too). Upright: back, name and dots above, the tools below. With
  560 dp or more, one row above and nothing below (`CodeBarRules.Of`, by the width there is). Where the row does not hold them,
  wrap goes under the dots first, then next change, then whole file; the files and find stay. The dots also hold Share and
  Open in browser, under the pull request's number and title. A held button says its name.
- **The name** is one line, cut in its middle. Under it: a changed file's `+n −n` and folder, a repository file's branch and
  folder, a log's run.
- **The scroll handle** ([what draws the rows](android.md#screens)) says the line number at the top, on a removed line the one
  shown there. A screen lower than the handle needs, as with the keyboard up on its side, has none.
- **Find in file and Wrap** (`FindInFile`) are the same in every kind of file. While the box is open it has the tools' place.
  In a pull request's file, finding opens the lines that were left out.
- **Whole file** (a changed file only) opens every gap and asks nothing. It is one choice for all files
  ([stored](android.md#what-is-stored)). On or off, the line at the top stays there (`ChangedBlocks.Kept`), or the nearest one shown; off,
  the gaps opened by hand stay open.
- **Next change** goes to the next block of changed lines below the top, with three lines over it (`ChangedBlocks`); after the
  last to the first, which a screen reader is told. Comments do not stop it. Greyed in a file without changed lines.
- **A hit of the code search** opens the file on the hit's branch at its line. The line comes from what the answer says, else from
  the place it names when the word stands there, else it is the first line with the word. Its
  branch is named on its row when it is not the default one.
- Left as it is: a symlink shows its target's path as text, and a repository without a default branch in the answer is taken as empty.
- **What it rests on.** Documented (REST 7.1): Items - List (`scopePath`, `recursionLevel=oneLevel`) and Items - Get, both with a
  branch as `versionDescriptor`; `isDisabled`; the code search's `repository.id`, `includeSnippet`, and `matches` with `charOffset`
  and `length`. Assumed: a file's path as `scopePath` answers that file alone, a submodule is `commit`, what is not there is a
  404, an empty repository has no `defaultBranch`, a match has `line` and `codeSnippet`, and the offset counts characters
  (`SearchCode` manages without these three).

## Comments and long lines in a file

- `FileRows` places comments by the desktop's rules (`DiffThreads` in Core; [what they are and
  why](diff-viewer.md#comments-in-the-diff)): those on the file, on its old name or on a line this version does not have
  are above the first line, and one whose line may have moved says so. The phone reads comments without asking Azure DevOps
  to track them to the latest version, so it says that more often than the desktop does.
- `FilePage` shows a file with the comments read with that version of it, never newer comments on an older file.
- One line shows at most 3,000 characters, and a row under it says how many more there are: a minified file is one line.
