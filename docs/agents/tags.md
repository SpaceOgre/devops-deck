# Creating a tag

The dialog that creates a tag in a repository: a version's from the Releases page. The root [AGENTS.md](../../AGENTS.md)
rules apply: read it first. What a version is, its pattern and its branches are in
[Deployments and releases](deployments-releases.md); a tag may start a deployment, so
[Every way to production](ways-to-deploy.md#every-way-to-production) has its row.

## What must stay true

- **A tag that exists is never moved, replaced or deleted.** The client has no call for it: `GitClient.TagBody` always
  sends an old object id of zeros (`GitTagsTests`), and there is no Undo. The toast says that a tag is removed in the browser.
- **The dialog is the confirm.** Everything that will happen is said above its button (`TagForm.SummaryText`,
  `TagForm.StartsText`): the name, the repository, the commit with its title and branch, the message or that there is
  none, and that pipelines may start. It has no key of its own, and Enter never presses its button.
- **Nothing is read before it opens**, and nothing is sent that was not looked at again right before (below).
- **One request is sent, once.** Without a clear answer the tag is read, and the notice says whether it is there.
- **A message is left out only when the user says so.** A tag with one needs a wider token
  ([The message](#the-message)).
- Never in the log: a tag's name, its message, a branch's name, a commit's title.

## The parts

| Part | What it does |
|---|---|
| `Features/GitTags/` in Core | `TagReads` (every read), `GitTagNames` (git's rules for a name), `CommitBuild` (a commit's build), `TagCommit` |
| `Features/GitTags/` in the app | `TagForm` (the dialog, whatever kind of tag), `TagBranchField`, `TagCommitPicker`, `CreateGitTag` (the request, its answer in words) |
| `Features/Releases/` | `VersionTagChoices` (the versions offered on a branch, what is odd about a name), `VersionTagForm`, `TagVersion` (opens it) |

**Ways in**: **Tag v2.9.0…** on a version that is not tagged yet (`tag-version`; not on one whose version before it is
missing too), **New tag…** in the page's toolbar and "Releases: new tag…" in the palette (`new-tag`). The repository, the
tag's form, main and the release branches are the profile's `versioning`; a name is made with `VersionNames.TagName`, never
with a "v" in the code.

## The version dialog

- **Branch**: main and the release branches first (`VersionTagChoices.Order`), then the others. On main the next version
  and the next major one are offered, on a release branch its next patch, by the tags as they are when the dialog opens.
  Any other branch offers none, and a name is typed (**Other…**).
- **A name that is odd is allowed**, and said: another form than the profile's (the Releases page will not show it), another
  line than the release branch's, lower than a version there is. One that exists, or that git refuses, is not.
- **Commit**: the branch's newest, or one from the list (50 at a time, searched among those read; a pasted id of 7 to 40
  digits is looked up and must be on the branch). The list stands in the place of the fields, the dialog's own
  button uses the commit meanwhile (`TagForm.Review`), and Esc goes back.
- **Its build** (`CommitBuild.Of`): the newest finished run of **each** pipeline on that commit, a failed one first. Only
  the chosen branch's runs are read, so a commit that was built on another one says "no build of this branch", and that
  only when every run since the commit is among those read (200), else "not read". A failed or unfinished build
  is said at the top of the dialog, and never stops anything.
- **What the tag starts**: the pipelines that the newest version's tag started by itself (a run whose reason is a push).
  When the profile deploys with one of them, each target is listed with what runs there now, by the guards of
  [Ways to deploy](ways-to-deploy.md): production makes the button red, and an older version, or one that cannot be compared,
  needs the environment's name typed.

## The message

A tag with a message is an annotated tag: another endpoint and a wider scope (`TokenScopes.TagMessages`), which also lets a
token create and manage repositories. The app never needs it and cannot see whether a token has it.

- The box starts with "Version 2.9.0" and follows the version until it is edited.
- **Refused** (403 or 401 that does not name a permission): the dialog opens again with everything as it was, says why, and
  has **Create without the message** as a button of its own (`ActionForm.AsksAgain`,
  [Actions](actions.md#a-form-that-asks-again)). The refusal is kept with the token's other seen writes, and the box then
  starts empty with a line that says why.
- **A missing permission** ("Create tag" of the repository) is told apart (`CreateGitTag.IsPermission`, and the plain
  tag's `updateStatus`): no scope helps, so it is never kept as a refused scope.

## Right before sending

In this order; the first that fails sends nothing:

1. The connection and the profile are the dialog's.
2. What runs where the tag deploys is the same (production is read right then).
3. No tag has the name, without regard to capitals: it says on which commit, and who made it when it has a message.
4. The branch still exists and holds the commit.
5. The branch's newest commit is the one that was shown, when the newest was chosen. If it moved, the dialog opens again:
   its button still means the commit that was chosen, and **Take the newest** is a button beside. It never moves along.

Then the request, then the tag is read: its commit must be the chosen one. The page reads its tags again and selects the
new version.

## Requests

| When | Requests |
|---|---|
| Before the dialog | none |
| It opens | tags, branches, commits, the branch's runs, the runs of the newest version's tag (5), then what is in it: the commits in batches, and the work items' link query and titles |
| The profile deploys with a pipeline the last tag started | the deployment lists, when they were last read over a minute ago |
| Another branch | commits, its runs, what is in it |
| Another commit | what is in it; a pasted id: the commit, and whether it is on the branch |
| Create | the deployments again (production only), tags, the branch, whether the commit is on it (only when it is not the newest), the write, the tag |

## Documented and assumed

Read on Learn 2026-12-24 (REST 7.1); nothing was tried.

- Documented: Annotated Tags - Create needs `vso.code_manage`, Refs - Update Refs `vso.code_write`. Refs - Update Refs answers
  200 also when it refuses, with `success` and `updateStatus` for each ref.
- Assumed: that Annotated Tags - Create refuses a name that exists, and never moves it. The name is looked up right before.
- Assumed: that it refuses a token without the scope with 403 or 401. Such an answer that names no permission
  (`TF401027`, a `NeedsPermission` type) is taken as the scope's.
- Assumed: that Commits - Get finds a commit by the first 7 or more digits of its id; one that is not found or not unique
  is said so.
- Assumed: that a tag's name may differ from another only in capitals on the server, so the app compares without them.
- Assumed: that Builds - List takes `branchName=refs/tags/{name}`, and that a run a tag started has the reason
  `individualCI` or `batchedCI`.

## Fixtures

`tools/fixtures/make_tags.py` writes `fixtures/default/tags/` and its lines in the manifest: main with a built newest commit
and a failed one under it, a release branch whose newest did not build, one without builds, a commit that is on another
branch only, and what `v2.8.0` started. An answer does not change with what was sent, so a new version does not show in the
list afterwards. The refusals, a name taken in between, a moved branch and a lost answer are the tests' own
(`VersionTagFormTests`).

`--action`: `select-version:v2.9.0,tag-version` or `new-tag`, then `branch:<name>`, `version:<name>`, `commit:<id>`,
`message:<text>`, `commits` (opens the list).
